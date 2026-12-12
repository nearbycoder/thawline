using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Thawline.View
{
    /// <summary>Orthographic camera measured in cells: smooth zoom toward a screen anchor, drag/axis panning, gentle shake.</summary>
    public sealed class CameraController : MonoBehaviour
    {
        public Camera Cam { get; private set; }
        public Vector2 Pos;
        public float Zoom = 36f;       // orthographic half-height, in cells
        public float TargetZoom = 36f;
        public float MinZoom = 4.5f, MaxZoom = 2300f;
        Vector2 center;
        float radius = 2000f;
        bool anchored;
        Vector2 anchorScreen, anchorWorld;
        float shake;
        Vector2 velocity;
        public bool Follow;
        public Vector2 FollowTarget;

        public void Init()
        {
            Cam = gameObject.GetComponent<Camera>();
            if (Cam == null) Cam = gameObject.AddComponent<Camera>();
            Cam.orthographic = true;
            Cam.clearFlags = CameraClearFlags.SolidColor;
            Cam.backgroundColor = new Color(0.008f, 0.012f, 0.03f, 1f);
            Cam.nearClipPlane = 0.1f;
            Cam.farClipPlane = 100f;
            Cam.allowHDR = true;
            Cam.allowMSAA = false;
            var data = gameObject.GetComponent<UniversalAdditionalCameraData>();
            if (data == null) data = gameObject.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.None;
            data.renderShadows = false;
            transform.position = new Vector3(Pos.x, Pos.y, -10f);
        }

        public void SetWorld(Vector2 c, float r)
        {
            center = c;
            radius = r;
            MaxZoom = r * 1.12f;
        }

        public void Jump(Vector2 p, float zoom)
        {
            Pos = p;
            Zoom = TargetZoom = Mathf.Clamp(zoom, MinZoom, MaxZoom);
            anchored = false;
            velocity = Vector2.zero;
            Apply();
        }

        public float Aspect => Cam.aspect;
        public float CellsPerPixel => 2f * Zoom / Mathf.Max(1, Screen.height);

        public Vector2 ScreenToWorld(Vector2 sp)
        {
            float h = Zoom, w = Zoom * Cam.aspect;
            float x = Pos.x + (sp.x / Mathf.Max(1, Screen.width) * 2f - 1f) * w;
            float y = Pos.y + (sp.y / Mathf.Max(1, Screen.height) * 2f - 1f) * h;
            return new Vector2(x, y);
        }

        public Vector2 WorldToScreen(Vector2 wp)
        {
            float h = Zoom, w = Zoom * Cam.aspect;
            return new Vector2(((wp.x - Pos.x) / w * 0.5f + 0.5f) * Screen.width, ((wp.y - Pos.y) / h * 0.5f + 0.5f) * Screen.height);
        }

        public Rect ViewRect
        {
            get
            {
                float h = Zoom, w = Zoom * Cam.aspect;
                return new Rect(Pos.x - w, Pos.y - h, w * 2, h * 2);
            }
        }

        public void ZoomBy(float factor, Vector2 screenAnchor)
        {
            TargetZoom = Mathf.Clamp(TargetZoom * factor, MinZoom, MaxZoom);
            anchored = true;
            anchorScreen = screenAnchor;
            anchorWorld = ScreenToWorld(screenAnchor);
        }

        public void PanPixels(Vector2 screenDelta)
        {
            Pos -= screenDelta * CellsPerPixel;
            anchored = false;
            velocity = -screenDelta * CellsPerPixel / Mathf.Max(Time.unscaledDeltaTime, 0.001f);
        }

        public void ReleasePan(bool keepMomentum)
        {
            if (!keepMomentum) velocity = Vector2.zero;
        }

        public void PanAxis(Vector2 axis, float dt)
        {
            if (axis.sqrMagnitude < 0.0001f) return;
            Pos += axis * (Zoom * 1.6f * dt);
            anchored = false;
            velocity = Vector2.zero;
        }

        /// <summary>1 normally; 0 when the player turned screen shake off.</summary>
        public float ShakeScale = 1f;

        public void Shake(float amount) => shake = Mathf.Max(shake, amount * ShakeScale);

        public void Tick(float dt)
        {
            float k = 1f - Mathf.Exp(-dt * 14f);
            float before = Zoom;
            Zoom = Mathf.Exp(Mathf.Lerp(Mathf.Log(Zoom), Mathf.Log(TargetZoom), k));
            if (anchored)
            {
                // keep the anchor point under the cursor while zooming
                Vector2 now = ScreenToWorld(anchorScreen);
                Pos += anchorWorld - now;
                if (Mathf.Abs(Zoom - TargetZoom) < 0.0005f * TargetZoom) anchored = false;
            }
            else if (velocity.sqrMagnitude > 0.01f)
            {
                Pos += velocity * dt;
                velocity *= Mathf.Exp(-dt * 6f);
            }
            if (Follow)
            {
                Pos = Vector2.Lerp(Pos, FollowTarget, 1f - Mathf.Exp(-dt * 2.5f));
            }
            // clamp to the disc
            Vector2 d = Pos - center;
            float lim = radius * 1.02f;
            if (d.magnitude > lim) Pos = center + d.normalized * lim;
            shake = Mathf.Max(0, shake - dt * 3f);
            Apply();
            _ = before;
        }

        void Apply()
        {
            if (Cam == null) return;
            Vector2 s = Vector2.zero;
            if (shake > 0)
            {
                float a = Time.unscaledTime * 53f;
                s = new Vector2(Mathf.Sin(a), Mathf.Cos(a * 1.3f)) * shake * Zoom * 0.02f;
            }
            Cam.orthographicSize = Zoom;
            transform.position = new Vector3(Pos.x + s.x, Pos.y + s.y, -10f);
        }
    }
}
