// Copyright (c) Wojciech Figat. All rights reserved.

#include "Engine/Render2D/MSDFOverlapResolver.h"
#include <ThirdParty/catch2/catch.hpp>

namespace
{
    void AddPolygon(msdfgen::Shape& shape, std::initializer_list<msdfgen::Point2> points)
    {
        msdfgen::Contour& contour = shape.addContour();
        const msdfgen::Point2* p = points.begin();
        const int32 count = (int32)points.size();
        for (int32 i = 0; i < count; i++)
            contour.addEdge(msdfgen::EdgeHolder(p[i], p[(i + 1) % count]));
    }

    // Area enclosed by the contours (straight edges only). Overlapping parts are counted once per contour.
    double GetArea(const msdfgen::Shape& shape)
    {
        double area = 0.0;
        for (const msdfgen::Contour& contour : shape.contours)
        {
            for (const msdfgen::EdgeHolder& edge : contour.edges)
                area += msdfgen::crossProduct(edge->point(0.0), edge->point(1.0)) * 0.5;
        }
        return Math::Abs(area);
    }
}

TEST_CASE("MSDFOverlapResolver")
{
    using Result = MSDFOverlapResolver::Result;
    msdfgen::Shape shape;

    SECTION("Test Separate Contours")
    {
        AddPolygon(shape, { { 0, 0 }, { 4, 0 }, { 4, 4 }, { 0, 4 } });
        AddPolygon(shape, { { 6, 0 }, { 10, 0 }, { 10, 4 }, { 6, 4 } });
        CHECK(MSDFOverlapResolver::Resolve(shape) == Result::Unchanged);
        CHECK(shape.contours.size() == 2);
        CHECK(GetArea(shape) == Approx(32.0));
    }

    SECTION("Test Hole")
    {
        // The inner contour winds the other way, so it has to stay a hole
        AddPolygon(shape, { { 0, 0 }, { 10, 0 }, { 10, 10 }, { 0, 10 } });
        AddPolygon(shape, { { 3, 3 }, { 3, 7 }, { 7, 7 }, { 7, 3 } });
        CHECK(MSDFOverlapResolver::Resolve(shape) == Result::Unchanged);
        CHECK(shape.contours.size() == 2);
        CHECK(GetArea(shape) == Approx(84.0));
    }

    SECTION("Test Overlapping Contours")
    {
        // Two 4x4 squares sharing a 2x2 corner
        AddPolygon(shape, { { 0, 0 }, { 4, 0 }, { 4, 4 }, { 0, 4 } });
        AddPolygon(shape, { { 2, 2 }, { 6, 2 }, { 6, 6 }, { 2, 6 } });
        CHECK(MSDFOverlapResolver::Resolve(shape) == Result::Resolved);
        CHECK(shape.contours.size() == 1);
        CHECK(shape.validate());
        CHECK(GetArea(shape) == Approx(28.0));
        CHECK(MSDFOverlapResolver::Resolve(shape) == Result::Unchanged);
    }

    SECTION("Test Crossing Bars")
    {
        // A plus sign made of two bars
        AddPolygon(shape, { { 0, 4 }, { 10, 4 }, { 10, 6 }, { 0, 6 } });
        AddPolygon(shape, { { 4, 0 }, { 6, 0 }, { 6, 10 }, { 4, 10 } });
        CHECK(MSDFOverlapResolver::Resolve(shape) == Result::Resolved);
        CHECK(shape.contours.size() == 1);
        CHECK(shape.validate());
        CHECK(GetArea(shape) == Approx(36.0));
    }

    SECTION("Test Self Intersection")
    {
        // A single contour that runs over itself (like the crossbar of the 'e' in Roboto 3)
        AddPolygon(shape, { { 0, 0 }, { 8, 0 }, { 8, 6 }, { 2, 6 }, { 2, 2 }, { 4, 2 }, { 4, 8 }, { 0, 8 } });
        CHECK(MSDFOverlapResolver::Resolve(shape) == Result::Resolved);
        CHECK(shape.validate());
        CHECK(MSDFOverlapResolver::Resolve(shape) == Result::Unchanged);
    }
}
