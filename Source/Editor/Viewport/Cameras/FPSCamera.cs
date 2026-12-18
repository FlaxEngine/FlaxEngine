// Copyright (c) Wojciech Figat. All rights reserved.

#if USE_LARGE_WORLDS
using Real = System.Double;
#else
using Real = System.Single;
#endif

using FlaxEditor.Gizmo;
using FlaxEngine;

namespace FlaxEditor.Viewport.Cameras
{
    /// <summary>
    /// Implementation of <see cref="ViewportCamera"/> that simulated the first-person camera which can fly though the scene.
    /// </summary>
    /// <seealso cref="FlaxEditor.Viewport.Cameras.ViewportCamera" />
    [HideInEditor]
    public class FPSCamera : ViewportCamera
    {
        private const float FlyMoveInertiaResponse = 30.0f;
        private const float FlyLookInertiaResponse = 55.0f;
        private const float FlyInertiaStopThresholdSq = 0.000001f;
        private const float ZoomSpeed = 20.0f;

        private Transform _startMove;
        private Transform _endMove;
        private Vector3 _flyMoveDelta;
        private Float2 _flyMouseDelta;
        private float _zoomDelta;
        private float _moveStartTime = -1;
        private float _additionalFOV;

        /// <summary>
        /// Gets a value indicating whether this viewport is animating movement.
        /// </summary>
        public bool IsAnimatingMove => _moveStartTime > Mathf.Epsilon;

        /// <summary>
        /// The target point location. It's used to orbit around it when user clicks Alt+LMB.
        /// </summary>
        public Vector3 TargetPoint = new Vector3(-200);

        /// <summary>
        /// Additional field of view used for zooming the camera in and out.
        /// </summary>
        public float AdditionalZoomFOV
        {
            get => _additionalFOV;
            private set => _additionalFOV = Mathf.Clamp(value, 5 - Viewport.FieldOfView, 160f - Viewport.FieldOfView);
        }

        /// <summary>
        /// Sets view.
        /// </summary>
        /// <param name="position">The view position.</param>
        /// <param name="direction">The view direction.</param>
        public void SetView(Vector3 position, Vector3 direction)
        {
            if (IsAnimatingMove)
                return;

            ResetDeltas();

            // Rotate and move
            Viewport.ViewPosition = position;
            Viewport.ViewDirection = direction;
        }

        /// <summary>
        /// Sets view.
        /// </summary>
        /// <param name="position">The view position.</param>
        /// <param name="orientation">The view rotation.</param>
        public void SetView(Vector3 position, Quaternion orientation)
        {
            if (IsAnimatingMove)
                return;

            ResetDeltas();

            // Rotate and move
            Viewport.ViewPosition = position;
            Viewport.ViewOrientation = orientation;
        }

        /// <summary>
        /// Start animating viewport movement to the target transformation.
        /// </summary>
        /// <param name="position">The target position.</param>
        /// <param name="orientation">The target orientation.</param>
        public void MoveViewport(Vector3 position, Quaternion orientation)
        {
            MoveViewport(new Transform(position, orientation));
        }

        /// <summary>
        /// Start animating viewport movement to the target transformation.
        /// </summary>
        /// <param name="target">The target transform.</param>
        public void MoveViewport(Transform target)
        {
            ResetDeltas();

            _startMove = Viewport.ViewTransform;
            _endMove = target;
            _moveStartTime = Time.UnscaledGameTime;
        }

        private static float GetInertiaAmount(float dt, float response)
        {
            return 1.0f - Mathf.Exp(-Mathf.Max(dt, 0.0f) * response);
        }

        private void ResetDeltas()
        {
            _flyMoveDelta = Vector3.Zero;
            _flyMouseDelta = Float2.Zero;
            _zoomDelta = 0.0f;
        }

        private bool HasFlyInertia()
        {
            return _flyMoveDelta.LengthSquared >= FlyInertiaStopThresholdSq || _flyMouseDelta.LengthSquared >= FlyInertiaStopThresholdSq;
        }

        private void ApplyFlyInertia(float dt, ref Vector3 moveDelta, ref Float2 mouseDelta)
        {
            var moveAmount = GetInertiaAmount(dt, FlyMoveInertiaResponse);
            var lookAmount = GetInertiaAmount(dt, FlyLookInertiaResponse);
            _flyMoveDelta = Vector3.Lerp(_flyMoveDelta, moveDelta, moveAmount);
            _flyMouseDelta = Float2.Lerp(_flyMouseDelta, mouseDelta, lookAmount);

            if (moveDelta.IsZero && _flyMoveDelta.LengthSquared < FlyInertiaStopThresholdSq)
                _flyMoveDelta = Vector3.Zero;
            if (mouseDelta.IsZero && _flyMouseDelta.LengthSquared < FlyInertiaStopThresholdSq)
                _flyMouseDelta = Float2.Zero;

            moveDelta = _flyMoveDelta;
            mouseDelta = _flyMouseDelta;
        }

        /// <inheritdoc />
        public override void ShowSphere(ref BoundingSphere sphere, ref Quaternion orientation)
        {
            Vector3 position;
            if (Viewport.UseOrthographicProjection)
            {
                position = sphere.Center + Vector3.Backward * orientation * (sphere.Radius * 5.0f);
                Viewport.OrthographicScale = (float)Vector3.Distance(position, sphere.Center) / 1000;
            }
            else
            {
                // Calculate the distance so that the sphere fits roughly 70% in FOV.
                // Keep tiny targets usable and clip to the far plane so large objects do not disappear.
                var distance = Mathf.Min(1.4f * sphere.Radius / Mathf.Tan(Mathf.DegreesToRadians * Viewport.FieldOfView / 2), Viewport.FarPlane);
                position = sphere.Center - Vector3.Forward * orientation * distance;
            }
            TargetPoint = sphere.Center;
            MoveViewport(position, orientation);
        }

        /// <inheritdoc />
        public override void SetArcBallView(Quaternion orientation, Vector3 orbitCenter, Real orbitRadius)
        {
            base.SetArcBallView(orientation, orbitCenter, orbitRadius);

            TargetPoint = orbitCenter;
        }

        /// <inheritdoc />
        public override void Update(float deltaTime)
        {
            // Update animated movement
            if (IsAnimatingMove)
            {
                // Calculate linear progress
                float animationDuration = 0.5f;
                float time = Time.UnscaledGameTime;
                float progress = (time - _moveStartTime) / animationDuration;

                // Check for end
                if (progress >= 1.0f)
                {
                    // Animation has been finished
                    _moveStartTime = -1;
                }

                // Animate camera
                try
                {
                    float a = Mathf.Saturate(progress);
                    a = a * a * a;
                    var targetTransform = Transform.Lerp(_startMove, _endMove, a);
                    if (progress >= 1.0f)
                        targetTransform = _endMove; // Be precise
                    targetTransform.Scale = Vector3.Zero;
                    Viewport.ViewPosition = targetTransform.Translation;
                    Viewport.ViewOrientation = targetTransform.Orientation;
                }
                catch
                {
                    // Fix camera if lerp failed (eg. large world with NaNs inside)
                    Viewport.ViewPosition = Vector3.Zero;
                    Viewport.ViewOrientation = Quaternion.Identity;
                }
            }
        }

        /// <inheritdoc />
        public override void UpdateView(float dt, ref Vector3 moveDelta, ref Float2 mouseDelta, out bool centerMouse)
        {
            centerMouse = true;

            if (IsAnimatingMove)
                return;

            Viewport.GetInput(out var input);
            Viewport.GetPrevInput(out var prevInput);
            var transformGizmo = (Viewport as EditorGizmoViewport)?.Gizmos.Active as TransformGizmoBase;
            var isUsingGizmo = transformGizmo != null && transformGizmo.ActiveAxis != TransformGizmoBase.Axis.None;

            // Get current view properties
            var yaw = Viewport.Yaw;
            var pitch = Viewport.Pitch;
            var position = Viewport.ViewPosition;
            var rotation = Viewport.ViewOrientation;

            // Compute base vectors for camera movement
            var forward = Vector3.Forward * rotation;
            var up = Vector3.Up * rotation;
            var right = Vector3.Cross(forward, up);
            var targetDistance = (float)Vector3.Dot(TargetPoint - position, forward);
            if (targetDistance < 0.0001f)
                targetDistance = Mathf.Max((float)Vector3.Distance(ref position, ref TargetPoint), 0.0001f);

            // Update fly mode inertia
            var flyMoveDelta = moveDelta;
            var flyMouseDelta = mouseDelta;
            var useFlyInertia = Viewport.UseCameraEasing && (input.IsRotating || HasFlyInertia());
            if (useFlyInertia)
            {
                ApplyFlyInertia(dt, ref flyMoveDelta, ref flyMouseDelta);
                useFlyInertia = HasFlyInertia();
            }
            else
            {
                _flyMoveDelta = Vector3.Zero;
                _flyMouseDelta = Float2.Zero;
            }

            var useFlyMove = input.IsRotating || (useFlyInertia && !_flyMoveDelta.IsZero);
            var useFlyLook = input.IsRotating || (useFlyInertia && !_flyMouseDelta.IsZero);
            var updateTargetFromView = useFlyLook || (input.IsMoving && !mouseDelta.IsZero);

            // Dolly
            if (input.IsPanning || input.IsMoving)
            {
                Vector3.Transform(ref moveDelta, ref rotation, out Vector3 move);
                position += move;
            }
            if (useFlyMove)
            {
                Vector3.Transform(ref flyMoveDelta, ref rotation, out Vector3 move);
                position += move;
            }

            // Pan
            if (input.IsPanning)
            {
                var panningSpeed = (Viewport.RelativePanning)
                    ? Mathf.Abs((position - TargetPoint).Length) * 0.005f
                    : Viewport.PanningSpeed;

                if (Viewport.InvertPanning)
                {
                    position += up * (mouseDelta.Y * panningSpeed);
                    position += right * (mouseDelta.X * panningSpeed);
                }
                else
                {
                    position -= right * (mouseDelta.X * panningSpeed);
                    position -= up * (mouseDelta.Y * panningSpeed);
                }
            }

            // Move
            if (input.IsMoving)
            {
                // Move camera over XZ plane
                var projectedForward = Vector3.Normalize(new Vector3(forward.X, 0, forward.Z));
                position -= projectedForward * mouseDelta.Y;
                yaw += mouseDelta.X;
            }

            // Rotate or orbit
            if (useFlyLook)
            {
                yaw += flyMouseDelta.X;
                pitch += flyMouseDelta.Y;
            }
            else if (input.IsOrbiting && !isUsingGizmo && prevInput.IsOrbiting)
            {
                yaw += mouseDelta.X;
                pitch += mouseDelta.Y;
            }

            // Camera translations should carry the target point, but dolly zoom should not
            var positionBeforeZoom = position;

            if (input.IsZooming && !input.IsRotating)
            {
                var zoomDelta = Viewport.MouseWheelZoomSpeedFactor * input.MouseWheelDelta * 25.0f;
                if (zoomDelta > 0.0f && Viewport is Previews.AssetPreview)
                {
                    // Don't zoom in too much in asset previews
                    var distanceToTarget = (float)Vector3.Dot(TargetPoint - position, forward);
                    if (distanceToTarget > 0.0f)
                    {
                        zoomDelta = Mathf.Min(zoomDelta, Mathf.Max(distanceToTarget - Utilities.Units.Meters2Units * 1.1f, 0.0f));
                    }
                }
                _zoomDelta += zoomDelta;
            }
            if (Viewport.UseCameraEasing)
            {
                var zoomPrev = _zoomDelta;
                _zoomDelta = Mathf.Lerp(_zoomDelta, 0.0f, Mathf.Saturate(dt * ZoomSpeed));
                position += forward * (zoomPrev - _zoomDelta);
            }
            else
            {
                position += forward * _zoomDelta;
                _zoomDelta = 0.0f;
            }

            // Zoom in and out by changing FOV
            if (input.IsRotating && (input.ZoomInDown || input.ZoomOutDown))
            {
                float delta = (input.ZoomInDown ? -0.8f : 0.8f);
                AdditionalZoomFOV += delta;
            }
            else if (!input.IsRotating)
            {
                AdditionalZoomFOV = 0f;
            }

            // Move camera with the gizmo
            if (input.IsOrbiting && isUsingGizmo)
            {
                centerMouse = false;
                Viewport.ViewPosition += transformGizmo.LastDelta.Translation;
                return;
            }

            // Update view
            Viewport.Yaw = yaw;
            Viewport.Pitch = pitch;
            if (input.IsOrbiting)
            {
                float orbitRadius = Mathf.Max((float)Vector3.Distance(ref position, ref TargetPoint), 0.0001f);
                Vector3 localPosition = Viewport.ViewDirection * (-1 * orbitRadius);
                Viewport.ViewPosition = TargetPoint + localPosition;
            }
            else
            {
                if (updateTargetFromView)
                    TargetPoint = positionBeforeZoom + Viewport.ViewDirection * targetDistance;
                else
                    TargetPoint += positionBeforeZoom - Viewport.ViewPosition;
                Viewport.ViewPosition = position;
            }
        }
    }
}
