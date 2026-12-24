using System.Numerics;
using Chowme.Core;

namespace Chowme.Rendering;

/// <summary>Right-handed orbit camera with perspective / orthographic projection.</summary>
public sealed class OrbitCamera
{
    public Vector3 Target { get; set; }
    public float Distance { get; set; } = 5f;
    public float Yaw { get; set; } = 0.65f;
    public float Pitch { get; set; } = 0.42f;
    public float FieldOfViewDeg { get; set; } = 36f;
    public bool Orthographic { get; set; }

    public float SceneRadius { get; private set; } = 1f;
    public float Aspect { get; private set; } = 1f;
    public Matrix4x4 View { get; private set; } = Matrix4x4.Identity;
    public Matrix4x4 Projection { get; private set; } = Matrix4x4.Identity;
    public Matrix4x4 ViewProjection { get; private set; } = Matrix4x4.Identity;
    public Vector3 Position { get; private set; }

    public const float MinPitch = -1.5608f;
    public const float MaxPitch = 1.5608f;

    public Vector3 Forward => Vector3.Normalize(Target - Position);
    public Vector3 Right => Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitY));
    public Vector3 Up => Vector3.Normalize(Vector3.Cross(Right, Forward));

    public float NearPlane => MathF.Max(0.001f, MathF.Min(Distance * 0.02f, MathF.Max(0.0001f * SceneRadius, Distance - SceneRadius * 4f)));
    public float FarPlane => Distance + SceneRadius * 30f + NearPlane * 2000f + 10f;

    public void Fit(Bounds3 bounds, bool resetAngles)
    {
        if (bounds.IsEmpty)
        {
            Target = Vector3.Zero;
            SceneRadius = 1f;
            Distance = 3f;
        }
        else
        {
            SceneRadius = MathF.Max(bounds.Radius, 1e-4f);
            Target = bounds.Center;
            float halfFov = FieldOfViewDeg * MathF.PI / 360f;
            Distance = SceneRadius / MathF.Sin(halfFov) * 1.10f;
        }
        if (resetAngles)
        {
            Yaw = 0.65f;
            Pitch = 0.42f;
        }
    }

    public void SetAngles(float yaw, float pitch)
    {
        Yaw = yaw;
        Pitch = Math.Clamp(pitch, MinPitch, MaxPitch);
    }

    public void Orbit(float dx, float dy)
    {
        Yaw -= dx * 0.0065f;
        Pitch = Math.Clamp(Pitch - dy * 0.0065f, MinPitch, MaxPitch);
    }

    public void Pan(float dx, float dy, float viewportHeight)
    {
        if (viewportHeight <= 1) return;
        float height;
        if (Orthographic)
            height = 2f * Distance * MathF.Tan(FieldOfViewDeg * MathF.PI / 360f);
        else
            height = 2f * Distance * MathF.Tan(FieldOfViewDeg * MathF.PI / 360f);
        float worldPerPixel = height / viewportHeight;
        Target += -Right * (dx * worldPerPixel) + Up * (dy * worldPerPixel);
    }

    public void Zoom(float wheelDelta)
    {
        float factor = MathF.Exp(-wheelDelta * 0.00125f);
        float min = MathF.Max(SceneRadius * 0.015f, 1e-5f);
        float max = SceneRadius * 250f + 1f;
        Distance = Math.Clamp(Distance * factor, min, max);
    }

    public void Update(float aspect)
    {
        Aspect = MathF.Max(aspect, 0.001f);
        float radius = MathF.Max(SceneRadius, 1e-4f);
        Distance = Math.Clamp(Distance, MathF.Max(radius * 0.01f, 1e-5f), radius * 300f + 2f);

        // In narrow viewports (for example compare mode), pull the camera back so the model
        // still fits horizontally. This keeps the whole bounding sphere inside both extents.
        float tanHalfV = MathF.Tan(FieldOfViewDeg * MathF.PI / 360f);
        float tanHalfH = tanHalfV * Aspect;
        float aspectPull = 1f;
        if (tanHalfH > 1e-5f)
        {
            float sinV = MathF.Sin(FieldOfViewDeg * MathF.PI / 360f);
            float sinH = tanHalfH / MathF.Sqrt(1f + tanHalfH * tanHalfH);
            aspectPull = MathF.Max(1f, sinV / sinH);
        }
        float fitDistance = Distance * aspectPull;

        float cp = MathF.Cos(Pitch);
        Position = Target + new Vector3(
            fitDistance * cp * MathF.Sin(Yaw),
            fitDistance * MathF.Sin(Pitch),
            fitDistance * cp * MathF.Cos(Yaw));

        View = Matrix4x4.CreateLookAt(Position, Target, Vector3.UnitY);

        float near = MathF.Max(0.0001f, MathF.Min(fitDistance * 0.02f, fitDistance - radius * 3f));
        if (near <= 0.0001f) near = MathF.Max(0.0001f, radius * 0.005f);
        float far = fitDistance + radius * 30f + near * 2000f + 10f;
        if (far <= near * 2f) far = near * 2f + radius * 10f + 10f;

        if (Orthographic)
        {
            float h = 2f * Distance * MathF.Tan(FieldOfViewDeg * MathF.PI / 360f);
            float w = h * Aspect;
            Projection = Matrix4x4.CreateOrthographic(w, h, near, far);
        }
        else
        {
            Projection = Matrix4x4.CreatePerspectiveFieldOfView(FieldOfViewDeg * MathF.PI / 180f, Aspect, near, far);
        }

        ViewProjection = View * Projection;
    }

    /// <summary>Builds a world-space picking ray from pixel coordinates relative to the viewport.</summary>
    public bool GetRay(float pixelX, float pixelY, float viewportWidth, float viewportHeight, out Vector3 origin, out Vector3 direction)
    {
        origin = Position;
        direction = Forward;
        if (viewportWidth <= 1 || viewportHeight <= 1) return false;
        Update(viewportWidth / viewportHeight);

        float ndcX = pixelX / viewportWidth * 2f - 1f;
        float ndcY = 1f - pixelY / viewportHeight * 2f;

        if (!Matrix4x4.Invert(ViewProjection, out var inv)) return false;

        var p0 = Vector4.Transform(new Vector4(ndcX, ndcY, 0f, 1f), inv);
        var p1 = Vector4.Transform(new Vector4(ndcX, ndcY, 1f, 1f), inv);
        if (MathF.Abs(p0.W) < 1e-9f || MathF.Abs(p1.W) < 1e-9f) return false;
        Vector3 a = new Vector3(p0.X, p0.Y, p0.Z) / p0.W;
        Vector3 b = new Vector3(p1.X, p1.Y, p1.Z) / p1.W;
        Vector3 d = b - a;
        if (d.LengthSquared() < 1e-16f) return false;
        origin = a;
        direction = Vector3.Normalize(d);
        return true;
    }
}
