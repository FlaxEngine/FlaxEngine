// Copyright (c) Wojciech Figat. All rights reserved.

#pragma once

#include "Engine/Core/Templates.h"
#include "Engine/Core/Collections/Array.h"
#include "Engine/Core/Collections/Sorting.h"
#include "Engine/Core/Math/Mathd.h"
#include <ThirdParty/msdfgen/msdfgen.h>

/// <summary>
/// Removes overlaps from a glyph outline before MSDF generation. Fonts made from variable fonts often have overlapping or self-intersecting
/// contours (eg. the 'e' in Roboto 3, whose crossbar runs through the bowl). msdfgen measures the distance to every edge, so edges hidden inside
/// the filled area show up as seams. This splits the curves where they cross, drops the pieces that have the filled area on both sides
/// (nonzero fill rule, as font rasterizers use) and joins the remaining pieces into new contours. It is the same idea as Skia's path
/// simplification, reduced to what glyph outlines need (lines, quadratic and cubic curves).
/// </summary>
class MSDFOverlapResolver
{
public:
    /// <summary>
    /// The overlaps removal results.
    /// </summary>
    enum class Result
    {
        /// <summary>
        /// The outline has no overlaps, the shape was not changed.
        /// </summary>
        Unchanged,

        /// <summary>
        /// The overlaps were removed.
        /// </summary>
        Resolved,

        /// <summary>
        /// The outline could not be resolved (eg. edges lying on top of each other), the shape was not changed.
        /// </summary>
        Failed,
    };

private:
    using Point2 = msdfgen::Point2;
    using Vector2 = msdfgen::Vector2;

    struct Curve
    {
        // 1 = line, 2 = quadratic, 3 = cubic
        int32 Order = 1;
        Point2 P[4];

        Point2 Start() const
        {
            return P[0];
        }

        Point2 End() const
        {
            return P[Order];
        }

        Point2 Eval(double t) const
        {
            Point2 q[4];
            for (int32 i = 0; i <= Order; i++)
                q[i] = P[i];
            for (int32 k = Order; k > 0; k--)
            {
                for (int32 i = 0; i < k; i++)
                    q[i] = q[i] * (1.0 - t) + q[i + 1] * t;
            }
            return q[0];
        }

        Vector2 Direction(double t) const
        {
            Point2 d[3];
            for (int32 i = 0; i < Order; i++)
                d[i] = P[i + 1] - P[i];
            for (int32 k = Order - 1; k > 0; k--)
            {
                for (int32 i = 0; i < k; i++)
                    d[i] = d[i] * (1.0 - t) + d[i + 1] * t;
            }
            if (d[0].squaredLength() > 0.0)
                return d[0];
            return End() - Start(); // Control point on an end point
        }

        void Split(double t, Curve& a, Curve& b) const
        {
            Point2 q[4];
            for (int32 i = 0; i <= Order; i++)
                q[i] = P[i];
            a.Order = b.Order = Order;
            a.P[0] = q[0];
            b.P[Order] = q[Order];
            for (int32 k = 1; k <= Order; k++)
            {
                for (int32 i = 0; i <= Order - k; i++)
                    q[i] = q[i] * (1.0 - t) + q[i + 1] * t;
                a.P[k] = q[0];
                b.P[Order - k] = q[Order - k];
            }
        }

        Curve Sub(double t0, double t1) const
        {
            Curve left, right, unused;
            if (t1 < 1.0)
                Split(t1, left, unused);
            else
                left = *this;
            if (t0 <= 0.0)
                return left;
            left.Split(t0 / t1, unused, right);
            return right;
        }

        void Bounds(double& l, double& b, double& r, double& t) const
        {
            l = r = P[0].x;
            b = t = P[0].y;
            for (int32 i = 1; i <= Order; i++)
            {
                l = Math::Min(l, P[i].x);
                r = Math::Max(r, P[i].x);
                b = Math::Min(b, P[i].y);
                t = Math::Max(t, P[i].y);
            }
        }

        bool IsFlat(double tolerance) const
        {
            const Vector2 chord = End() - Start();
            const double length = chord.length();
            for (int32 i = 1; i < Order; i++)
            {
                const Vector2 v = P[i] - P[0];
                const double distance = length > 0.0 ? Math::Abs(msdfgen::crossProduct(v, chord)) / length : v.length();
                if (distance > tolerance)
                    return false;
            }
            return true;
        }

        void Reverse()
        {
            for (int32 i = 0; i < Order - i; i++)
                Swap(P[i], P[Order - i]);
        }
    };

    struct Hit
    {
        double A, B;
    };

    struct Cut
    {
        double T;
        int32 Vertex;

        bool operator<(const Cut& other) const
        {
            return T < other.T;
        }
    };

    struct Piece
    {
        Curve Path;
        int32 Start, End;
    };

    struct Crossing
    {
        double Position;
        int32 Winding;
    };

    struct Context
    {
        double FlatTolerance;
        int32 Budget;
        bool Failed;
        const Curve* A;
        const Curve* B;
        Array<Hit> Hits;
    };

    static bool BoundsOverlap(const Curve& a, const Curve& b, double margin)
    {
        double al, ab, ar, at, bl, bb, br, bt;
        a.Bounds(al, ab, ar, at);
        b.Bounds(bl, bb, br, bt);
        return al <= br + margin && bl <= ar + margin && ab <= bt + margin && bb <= at + margin;
    }

    static double Extent(const Curve& c)
    {
        double l, b, r, t;
        c.Bounds(l, b, r, t);
        return Math::Max(r - l, t - b);
    }

    static Vector2 Derivative(const Curve& c, double t)
    {
        return c.Direction(t) * (double)c.Order;
    }

    // Moves the point on the curve at t towards the given point (when the other curve's parameter is exact, eg. the end of an edge lying on this one)
    static double Project(const Curve& c, double t, Point2 p)
    {
        double distance = (c.Eval(t) - p).squaredLength();
        for (int32 i = 0; i < 16 && distance > 0.0; i++)
        {
            const Vector2 d = Derivative(c, t);
            const double length = d.squaredLength();
            if (length <= 0.0)
                break;
            const double next = Math::Clamp(t - msdfgen::dotProduct(c.Eval(t) - p, d) / length, 0.0, 1.0);
            const double nextDistance = (c.Eval(next) - p).squaredLength();
            if (!(nextDistance < distance))
                break;
            t = next;
            distance = nextDistance;
        }
        return t;
    }

    // Refines a crossing found on the flattened curves with Newton's method on the real curves: a flat curve (eg. a quadratic with all points on a line)
    // does not move at a constant speed, so the parameter read off its chord can be off.
    static void Refine(const Curve& a, const Curve& b, double& ta, double& tb)
    {
        double distance = (a.Eval(ta) - b.Eval(tb)).squaredLength();
        for (int32 i = 0; i < 16 && distance > 0.0; i++)
        {
            const Vector2 r = b.Eval(tb) - a.Eval(ta);
            const Vector2 da = Derivative(a, ta);
            const Vector2 db = Derivative(b, tb);
            const double determinant = msdfgen::crossProduct(da, db);
            if (Math::Abs(determinant) <= 1e-12 * da.length() * db.length())
                break;
            const double na = Math::Clamp(ta + msdfgen::crossProduct(r, db) / determinant, 0.0, 1.0);
            const double nb = Math::Clamp(tb + msdfgen::crossProduct(r, da) / determinant, 0.0, 1.0);
            const double nextDistance = (a.Eval(na) - b.Eval(nb)).squaredLength();
            if (!(nextDistance < distance))
                break;
            ta = na;
            tb = nb;
            distance = nextDistance;
        }
    }

    // exactA/exactB: the parameter is the exact end of a subdivided part (only the other one needs refining)
    static void AddHit(Context& context, double ta, double tb, bool exactA = false, bool exactB = false)
    {
        if (exactB)
            ta = Project(*context.A, ta, context.B->Eval(tb));
        else if (exactA)
            tb = Project(*context.B, tb, context.A->Eval(ta));
        else
            Refine(*context.A, *context.B, ta, tb);
        for (const Hit& hit : context.Hits)
        {
            if (Math::Abs(hit.A - ta) < 1e-7 && Math::Abs(hit.B - tb) < 1e-7)
                return;
        }
        context.Hits.Add({ ta, tb });
    }

    // Finds the crossings of two curves by subdividing them until both parts are flat, then intersecting the chords.
    static void Intersect(Context& context, const Curve& a, double a0, double a1, const Curve& b, double b0, double b1, int32 depth)
    {
        if (context.Failed)
            return;
        if (--context.Budget < 0)
        {
            context.Failed = true; // Most likely the curves lie on top of each other
            return;
        }
        if (!BoundsOverlap(a, b, context.FlatTolerance))
            return;
        const bool aFlat = a.Order == 1 || a.IsFlat(context.FlatTolerance);
        const bool bFlat = b.Order == 1 || b.IsFlat(context.FlatTolerance);
        if ((aFlat && bFlat) || depth >= 60)
        {
            const Vector2 da = a.End() - a.Start();
            const Vector2 db = b.End() - b.Start();
            const Vector2 ab = b.Start() - a.Start();
            const double denominator = msdfgen::crossProduct(da, db);
            const double la = da.length();
            const double lb = db.length();
            if (Math::Abs(denominator) <= 1e-12 * la * lb)
            {
                // Parallel: if the chords overlap along a stretch (edges on top of each other, eg. the top of a 'T' bar and of its stem),
                // split each one where the other one ends; the duplicate pieces are merged later
                if (la > 0.0 && lb > 0.0 && Math::Abs(msdfgen::crossProduct(ab, da)) / la <= context.FlatTolerance)
                {
                    const double s0 = msdfgen::dotProduct(ab, da) / (la * la);
                    const double s1 = msdfgen::dotProduct(b.End() - a.Start(), da) / (la * la);
                    const double overlap = (Math::Min(1.0, Math::Max(s0, s1)) - Math::Max(0.0, Math::Min(s0, s1))) * la;
                    if (overlap > 4.0 * context.FlatTolerance)
                    {
                        const double u0 = msdfgen::dotProduct(a.Start() - b.Start(), db) / (lb * lb);
                        const double u1 = msdfgen::dotProduct(a.End() - b.Start(), db) / (lb * lb);
                        if (s0 > 0.0 && s0 < 1.0)
                            AddHit(context, a0 + (a1 - a0) * s0, b0, false, true);
                        if (s1 > 0.0 && s1 < 1.0)
                            AddHit(context, a0 + (a1 - a0) * s1, b1, false, true);
                        if (u0 > 0.0 && u0 < 1.0)
                            AddHit(context, a0, b0 + (b1 - b0) * u0, true, false);
                        if (u1 > 0.0 && u1 < 1.0)
                            AddHit(context, a1, b0 + (b1 - b0) * u1, true, false);
                    }
                }
                return;
            }
            const double s = msdfgen::crossProduct(ab, db) / denominator;
            const double u = msdfgen::crossProduct(ab, da) / denominator;
            const double eps = 1e-9;
            if (s < -eps || s > 1.0 + eps || u < -eps || u > 1.0 + eps)
                return;
            AddHit(context, a0 + (a1 - a0) * Math::Clamp(s, 0.0, 1.0), b0 + (b1 - b0) * Math::Clamp(u, 0.0, 1.0));
            return;
        }

        // Subdivide the curve that is not flat yet (the larger one when both are not)
        Curve c0, c1;
        if (!aFlat && (bFlat || Extent(a) >= Extent(b)))
        {
            const double am = (a0 + a1) * 0.5;
            a.Split(0.5, c0, c1);
            Intersect(context, c0, a0, am, b, b0, b1, depth + 1);
            Intersect(context, c1, am, a1, b, b0, b1, depth + 1);
        }
        else
        {
            const double bm = (b0 + b1) * 0.5;
            b.Split(0.5, c0, c1);
            Intersect(context, a, a0, a1, c0, b0, bm, depth + 1);
            Intersect(context, a, a0, a1, c1, bm, b1, depth + 1);
        }
    }

    static bool ToCurve(const msdfgen::EdgeSegment* edge, Curve& curve)
    {
        const int32 type = edge->type();
        if (type < 1 || type > 3)
            return false;
        curve.Order = type;
        const Point2* points = edge->controlPoints();
        for (int32 i = 0; i <= type; i++)
            curve.P[i] = points[i];
        return true;
    }

    static msdfgen::EdgeHolder ToEdge(const Curve& curve)
    {
        switch (curve.Order)
        {
        case 2:
            return msdfgen::EdgeHolder(curve.P[0], curve.P[1], curve.P[2]);
        case 3:
            return msdfgen::EdgeHolder(curve.P[0], curve.P[1], curve.P[2], curve.P[3]);
        default:
            return msdfgen::EdgeHolder(curve.P[0], curve.P[1]);
        }
    }

    static int32 AddVertex(Array<Point2>& vertices, const Point2& p, double tolerance)
    {
        for (int32 i = 0; i < vertices.Count(); i++)
        {
            if ((vertices[i] - p).length() <= tolerance)
                return i;
        }
        vertices.Add(p);
        return vertices.Count() - 1;
    }

    // Checks if the shape is filled right before and right after the scanline crossing that is the nearest to the given position
    static bool GetSides(const msdfgen::Shape& shape, double scanline, double position, double coincident, Array<Crossing>& crossings, bool& before, bool& after)
    {
        double positions[3];
        int directions[3];
        crossings.Clear();
        double nearest = MAX_double;
        for (const msdfgen::Contour& contour : shape.contours)
        {
            for (const msdfgen::EdgeHolder& edge : contour.edges)
            {
                const int32 count = edge->scanlineIntersections(positions, directions, scanline);
                for (int32 i = 0; i < count; i++)
                {
                    crossings.Add({ positions[i], directions[i] });
                    if (Math::Abs(positions[i] - position) < Math::Abs(nearest - position))
                        nearest = positions[i];
                }
            }
        }
        if (crossings.IsEmpty())
            return false;
        int32 winding = 0;
        int32 own = 0;
        for (const Crossing& crossing : crossings)
        {
            if (Math::Abs(crossing.Position - nearest) <= coincident)
                own += crossing.Winding;
            else if (crossing.Position < nearest)
                winding += crossing.Winding;
        }
        before = winding != 0;
        after = winding + own != 0;
        return true;
    }

public:
    /// <summary>
    /// Removes the overlaps from the shape (nonzero fill rule). Call it before normalizing the shape and coloring the edges.
    /// </summary>
    /// <param name="shape">The glyph outline.</param>
    /// <returns>Whether the shape was changed, did not need it or could not be resolved (then it is left as it was).</returns>
    static Result Resolve(msdfgen::Shape& shape)
    {
        // Gather the curves
        Array<Curve> curves;
        for (const msdfgen::Contour& contour : shape.contours)
        {
            for (const msdfgen::EdgeHolder& edge : contour.edges)
            {
                Curve curve;
                if (!ToCurve(edge, curve))
                    return Result::Failed;
                if (curve.Start() == curve.End() && Extent(curve) <= 0.0)
                    continue; // Degenerate
                curves.Add(curve);
            }
        }
        if (curves.Count() < 2)
            return Result::Unchanged;
        double l, b, r, t;
        shape.bound(l, b, r, t);
        const double size = Math::Max(r - l, t - b);
        if (!(size > 0.0))
            return Result::Unchanged;
        const double vertexTolerance = size * 1e-6;

        // Vertices are shared by the pieces that meet there (end points and crossings)
        Array<Point2> vertices;
        Array<int32> startVertex;
        Array<int32> endVertex;
        startVertex.Resize(curves.Count());
        endVertex.Resize(curves.Count());
        for (int32 i = 0; i < curves.Count(); i++)
        {
            startVertex[i] = AddVertex(vertices, curves[i].Start(), vertexTolerance);
            endVertex[i] = AddVertex(vertices, curves[i].End(), vertexTolerance);
        }

        // Find the crossings of every pair of curves
        Array<Array<Cut>> splits;
        splits.Resize(curves.Count());
        bool anySplit = false;
        Context context;
        context.FlatTolerance = size * 1e-7;
        context.Failed = false;
        for (int32 i = 0; i < curves.Count(); i++)
        {
            for (int32 j = i + 1; j < curves.Count(); j++)
            {
                const Curve& a = curves[i];
                const Curve& c = curves[j];
                if (!BoundsOverlap(a, c, context.FlatTolerance))
                    continue;
                context.Budget = 20000;
                context.Hits.Clear();
                context.A = &a;
                context.B = &c;
                Intersect(context, a, 0.0, 1.0, c, 0.0, 1.0, 0);
                if (context.Failed)
                    return Result::Failed;
                for (const Hit& hit : context.Hits)
                {
                    // Crossings at an end point of a curve use that end point, so the pieces join up exactly
                    const Point2 pa = a.Eval(hit.A);
                    const Point2 pb = c.Eval(hit.B);
                    const bool aStart = (pa - a.Start()).length() <= vertexTolerance;
                    const bool aEnd = !aStart && (pa - a.End()).length() <= vertexTolerance;
                    const bool bStart = (pb - c.Start()).length() <= vertexTolerance;
                    const bool bEnd = !bStart && (pb - c.End()).length() <= vertexTolerance;
                    const bool aInside = !aStart && !aEnd;
                    const bool bInside = !bStart && !bEnd;
                    if (!aInside && !bInside)
                        continue; // Curves meeting at their end points (eg. neighbors in a contour)
                    Point2 p;
                    if (!aInside)
                        p = aStart ? a.Start() : a.End();
                    else if (!bInside)
                        p = bStart ? c.Start() : c.End();
                    else
                        p = (pa + pb) * 0.5;
                    const int32 vertex = AddVertex(vertices, p, vertexTolerance);
                    if (aInside)
                        splits[i].Add({ hit.A, vertex });
                    if (bInside)
                        splits[j].Add({ hit.B, vertex });
                    anySplit = true;
                }
            }
        }

        // Cut the curves into pieces between the crossings
        Array<Piece> pieces;
        for (int32 i = 0; i < curves.Count(); i++)
        {
            Array<Cut>& curveSplits = splits[i];
            Sorting::QuickSort(curveSplits);
            double t0 = 0.0;
            int32 v0 = startVertex[i];
            for (int32 k = 0; k <= curveSplits.Count(); k++)
            {
                const double t1 = k < curveSplits.Count() ? curveSplits[k].T : 1.0;
                const int32 v1 = k < curveSplits.Count() ? curveSplits[k].Vertex : endVertex[i];
                if (v1 == v0)
                    continue; // Same crossing found twice
                Piece piece;
                piece.Path = curves[i].Sub(t0, t1);
                piece.Path.P[0] = vertices[v0];
                piece.Path.P[piece.Path.Order] = vertices[v1];
                piece.Start = v0;
                piece.End = v1;
                pieces.Add(piece);
                t0 = t1;
                v0 = v1;
            }
        }

        // Keep the pieces that separate filled from empty space, oriented with the filled side on the left.
        // The winding numbers on both sides are read from a scanline through the middle of the piece: the crossings before the piece's own crossing
        // (the one nearest to the middle) add up to the winding on one side, adding the own crossing gives the other side. That needs no offset, so it
        // works for pieces lying very close to another curve too (eg. a crossing near the end of a curve leaves a sliver next to the other curve).
        // Crossings at the same spot as the own one come from edges lying on top of it and are counted together with it.
        // A scanline along x is used for steep pieces, and one along y (on a copy of the shape with x and y swapped) for flat ones.
        msdfgen::Shape transposed = shape;
        for (msdfgen::Contour& contour : transposed.contours)
        {
            for (msdfgen::EdgeHolder& edge : contour.edges)
            {
                Curve curve;
                ToCurve(edge, curve);
                for (int32 i = 0; i <= curve.Order; i++)
                    Swap(curve.P[i].x, curve.P[i].y);
                edge = ToEdge(curve);
            }
        }
        Array<Crossing> crossings;
        const double coincident = size * 1e-9;
        Array<Piece> kept;
        for (Piece& piece : pieces)
        {
            const Point2 middle = piece.Path.Eval(0.5);
            const Vector2 normal = piece.Path.Direction(0.5).getOrthonormal(true, true);
            if (!normal)
                continue;
            bool before = false;
            bool after = false;
            bool leftIsAfter;
            if (Math::Abs(normal.x) >= Math::Abs(normal.y))
            {
                if (!GetSides(shape, middle.y, middle.x, coincident, crossings, before, after))
                    return Result::Failed;
                leftIsAfter = normal.x > 0.0;
            }
            else
            {
                if (!GetSides(transposed, middle.x, middle.y, coincident, crossings, before, after))
                    return Result::Failed;
                leftIsAfter = normal.y > 0.0;
            }
            const bool left = leftIsAfter ? after : before;
            const bool right = leftIsAfter ? before : after;
            if (left == right)
                continue; // Hidden inside the glyph (or a sliver outside it)
            if (right)
            {
                piece.Path.Reverse();
                Swap(piece.Start, piece.End);
            }

            // Edges lying on top of each other leave the same piece twice, keep one
            bool duplicate = false;
            for (const Piece& other : kept)
            {
                if (other.Start == piece.Start && other.End == piece.End && other.Path.Order == piece.Path.Order)
                {
                    duplicate = true;
                    for (int32 i = 1; i < piece.Path.Order && duplicate; i++)
                        duplicate = (other.Path.P[i] - piece.Path.P[i]).length() <= vertexTolerance;
                    if (duplicate)
                        break;
                }
            }
            if (!duplicate)
                kept.Add(piece);
        }
        if (!anySplit && kept.Count() == pieces.Count())
            return Result::Unchanged;
        if (kept.IsEmpty())
            return Result::Failed;

        // Join the pieces into contours
        Array<Array<int32>> outgoing;
        outgoing.Resize(vertices.Count());
        for (int32 i = 0; i < kept.Count(); i++)
            outgoing[kept[i].Start].Add(i);
        Array<bool> used;
        used.Resize(kept.Count());
        used.SetAll(false);
        msdfgen::Shape result;
        for (int32 first = 0; first < kept.Count(); first++)
        {
            if (used[first])
                continue;
            msdfgen::Contour& contour = result.addContour();
            int32 current = first;
            for (int32 steps = 0;; steps++)
            {
                if (steps > kept.Count())
                    return Result::Failed;
                used[current] = true;
                contour.addEdge(ToEdge(kept[current].Path));
                const int32 vertex = kept[current].End;
                if (vertex == kept[first].Start)
                    break;

                // Continue with the piece that turns most to the left (keeps loops that touch at a point apart)
                const Vector2 incoming = kept[current].Path.Direction(1.0).normalize(true);
                int32 next = -1;
                double bestTurn = -10.0;
                for (int32 candidate : outgoing[vertex])
                {
                    if (used[candidate])
                        continue;
                    const Vector2 out = kept[candidate].Path.Direction(0.0).normalize(true);
                    const double turn = Math::Atan2(msdfgen::crossProduct(incoming, out), msdfgen::dotProduct(incoming, out));
                    if (turn > bestTurn)
                    {
                        bestTurn = turn;
                        next = candidate;
                    }
                }
                if (next < 0)
                    return Result::Failed; // Open chain
                current = next;
            }
        }
        shape.contours = result.contours;
        return Result::Resolved;
    }
};
