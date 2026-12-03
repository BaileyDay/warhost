using Godot;

namespace Warhost.View
{
    /// <summary>
    /// A strategy-game camera. It looks at a focus point on the ground from a distance,
    /// and everything the player does (pan, zoom, rotate) moves that focus, distance or
    /// heading. Zooming in also lowers the camera toward the horizon, so close up you
    /// look across the battle rather than straight down on it.
    /// </summary>
    public partial class CameraRig : Node3D
    {
        public const float MinDistance = 7f, MaxDistance = 520f;
        private const float NearPitch = 30f, FarPitch = 66f;       // degrees below the horizon

        public Camera3D Camera { get; private set; } = null!;

        public Vector3 Focus;
        /// <summary>Heading in radians. 0 looks "north": sim -y, toward the top of the 2D map.</summary>
        public float Yaw;
        public float Distance = 120f;

        private float _trauma;
        private float _shakeClock;

        public override void _Ready()
        {
            Camera = new Camera3D { Name = "Camera", Fov = 50f, Near = 0.5f, Far = 3000f };
            AddChild(Camera);
            Camera.MakeCurrent();
            Apply();
        }

        public void AddTrauma(float amount)
        {
            _trauma = Mathf.Clamp(_trauma + amount, 0f, 1f);
        }

        public override void _Process(double delta)
        {
            if (_trauma <= 0.001f) return;
            float dt = (float)delta;
            _shakeClock += dt;
            _trauma = Mathf.Max(0f, _trauma - dt * 2.4f);
            Apply();
        }

        public float PitchDegrees
        {
            get
            {
                float t = Mathf.InverseLerp(Mathf.Log(MinDistance), Mathf.Log(MaxDistance), Mathf.Log(Distance));
                return Mathf.Lerp(NearPitch, FarPitch, Mathf.Clamp(t, 0f, 1f));
            }
        }

        /// <summary>Flat direction the camera looks along, and the flat direction to its right.</summary>
        public Vector3 Forward { get { return new Vector3(-Mathf.Sin(Yaw), 0f, -Mathf.Cos(Yaw)); } }
        public Vector3 Right { get { return new Vector3(Mathf.Cos(Yaw), 0f, -Mathf.Sin(Yaw)); } }

        public void Apply()
        {
            Distance = Mathf.Clamp(Distance, MinDistance, MaxDistance);
            float pitch = Mathf.DegToRad(PitchDegrees);
            Vector3 back = -Forward;
            Vector3 offset = (back * Mathf.Cos(pitch) + Vector3.Up * Mathf.Sin(pitch)) * Distance;
            Vector3 target = Focus;

            if (_trauma > 0.001f)
            {
                float mag = _trauma * _trauma * Mathf.Clamp(Distance * 0.012f, 0.08f, 0.65f);
                float sx = (Mathf.Sin(_shakeClock * 47f) + Mathf.Sin(_shakeClock * 73f) * 0.5f) * mag;
                float sy = (Mathf.Cos(_shakeClock * 53f) + Mathf.Cos(_shakeClock * 89f) * 0.5f) * mag * 0.7f;
                target += Right * sx + Vector3.Up * sy;
            }

            Camera.Position = target + offset;
            Camera.LookAt(target, Vector3.Up);
        }

        public void Pan(float right, float forward)
        {
            Focus += Right * right + Forward * forward;
        }

        /// <summary>Zooms by a factor (below 1 = closer), keeping the ground under the cursor in place.</summary>
        public void ZoomAt(Vector2 screenPoint, float factor)
        {
            float before = Distance;
            Distance = Mathf.Clamp(Distance * factor, MinDistance, MaxDistance);
            float applied = Distance / before;
            if (ScreenToGround(screenPoint, out Vector3 ground))
            {
                Focus = ground + (Focus - ground) * applied;
            }
            Apply();
        }

        /// <summary>Where a screen point lands on the ground (y = 0). False if it points at the sky.</summary>
        public bool ScreenToGround(Vector2 screenPoint, out Vector3 ground)
        {
            Vector3 origin = Camera.ProjectRayOrigin(screenPoint);
            Vector3 direction = Camera.ProjectRayNormal(screenPoint);
            ground = Vector3.Zero;
            if (direction.Y > -0.0001f) return false;
            float t = -origin.Y / direction.Y;
            ground = origin + direction * t;
            return true;
        }

        /// <summary>World metres per screen pixel at the focus point, for mouse panning.</summary>
        public float MetresPerPixel(float viewportHeight)
        {
            return 2f * Distance * Mathf.Tan(Mathf.DegToRad(Camera.Fov) * 0.5f) / viewportHeight;
        }

        /// <summary>Points the camera at a rectangle of ground so that all of it is in view.</summary>
        public void Frame(Vector3 min, Vector3 max, float aspect)
        {
            Focus = (min + max) * 0.5f;
            Focus.Y = 0f;
            Yaw = 0f;
            float width = max.X - min.X + 30f;
            float depth = max.Z - min.Z + 30f;
            float halfFov = Mathf.DegToRad(Camera.Fov) * 0.5f;
            float forWidth = width * 0.5f / (Mathf.Tan(halfFov) * aspect);
            float forDepth = depth * 0.5f / Mathf.Tan(halfFov);
            Distance = Mathf.Max(forWidth, forDepth) * 1.25f;
            Apply();
        }
    }
}
