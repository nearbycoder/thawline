using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace Thawline.View
{
    public enum Device { Mouse, Touch, Gamepad }

    /// <summary>Per-frame summary of what the player asked for, from any device.</summary>
    public struct Intent
    {
        public Vector2 pointer;          // screen pixels (bottom-left origin)
        public bool pointerOverUI;
        public bool aimStart, aimHeld, aimRelease, aimCancel;
        public Vector2 aimAnchor;        // screen
        public bool quickThrow, quickHeld;
        public bool recall;
        public Vector2 recallAt;         // screen
        public Vector2 panPixels;
        public bool panEnded;
        public Vector2 panAxis;
        public float zoomFactor;         // multiplicative, 1 = none
        public Vector2 zoomAnchor;
        public float zoomAxis;           // -1..1 (positive = zoom in)
        public int select;               // -1 none
        public int cycle;
        public bool heatwave, constellation, relics, pause, back, fullscreen, screenshot, debugSpeed;
        public bool padClick;            // (A) pressed with the gamepad cursor over a HUD button
        public bool navKey;              // an arrow key was pressed (menus focus something if nothing is focused)
        public float scroll;             // gamepad right stick, scrolls long menus
        public Device device;
    }

    /// <summary>Reads mouse/keyboard, touch and gamepad directly from the Input System and merges them into an Intent.</summary>
    public sealed class InputController : MonoBehaviour
    {
        public Func<Vector2, bool> IsOverUI = _ => false;
        public Device LastDevice = Device.Mouse;
        public Vector2 GamepadCursor;
        public bool GamepadCursorVisible;

        bool mouseAiming, rmbDown, rmbPanning, mmbDown;
        Vector2 rmbStart;
        Vector2 aimAnchor;

        int touchAimId = -1;
        bool touchAiming, pinching;
        float pinchDist;
        Vector2 pinchMid;

        bool padAiming;
        float padCursorSpeed;

        void OnEnable()
        {
            EnhancedTouchSupport.Enable();
            GamepadCursor = new Vector2(Screen.width / 2f, Screen.height / 2f);
        }

        void OnDisable()
        {
            if (EnhancedTouchSupport.enabled) EnhancedTouchSupport.Disable();
        }

        public Intent Read(float dt)
        {
            var it = new Intent { select = -1, zoomFactor = 1f, device = LastDevice };
            ReadMouseKeyboard(ref it, dt);
            ReadTouch(ref it);
            ReadGamepad(ref it, dt);
            return it;
        }

        void ReadMouseKeyboard(ref Intent it, float dt)
        {
            var mouse = Mouse.current;
            var kb = Keyboard.current;
            if (mouse != null)
            {
                Vector2 p = mouse.position.ReadValue();
                bool moved = mouse.delta.ReadValue().sqrMagnitude > 0.5f;
                bool anyButton = mouse.leftButton.isPressed || mouse.rightButton.isPressed || mouse.middleButton.isPressed;
                if ((moved || anyButton) && Touchscreen.current?.primaryTouch.press.isPressed != true)
                {
                    LastDevice = Device.Mouse;
                    GamepadCursorVisible = false;
                }
                if (LastDevice == Device.Mouse)
                {
                    it.pointer = p;
                    it.pointerOverUI = IsOverUI(p);
                }

                if (mouse.leftButton.wasPressedThisFrame && !IsOverUI(p) && !touchAiming)
                {
                    mouseAiming = true;
                    aimAnchor = p;
                    it.aimStart = true;
                    it.device = Device.Mouse;
                }
                if (mouseAiming)
                {
                    it.aimAnchor = aimAnchor;
                    if (mouse.leftButton.isPressed) it.aimHeld = true;
                    if (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed)
                    {
                        it.aimRelease = true;
                        mouseAiming = false;
                    }
                }

                // right button: drag pans, click recalls
                if (mouse.rightButton.wasPressedThisFrame && !IsOverUI(p)) { rmbDown = true; rmbPanning = false; rmbStart = p; }
                if (rmbDown)
                {
                    if (!rmbPanning && (p - rmbStart).magnitude > 6f) rmbPanning = true;
                    if (rmbPanning) it.panPixels += mouse.delta.ReadValue();
                    if (!mouse.rightButton.isPressed)
                    {
                        if (!rmbPanning) { it.recall = true; it.recallAt = p; }
                        else it.panEnded = true;
                        rmbDown = false;
                    }
                }
                if (mouse.middleButton.wasPressedThisFrame && !IsOverUI(p)) mmbDown = true;
                if (mmbDown)
                {
                    it.panPixels += mouse.delta.ReadValue();
                    if (!mouse.middleButton.isPressed) { mmbDown = false; it.panEnded = true; }
                }

                Vector2 scroll = mouse.scroll.ReadValue();
                if (Mathf.Abs(scroll.y) > 0.01f && !IsOverUI(p))
                {
                    it.zoomFactor *= Mathf.Pow(1.0018f, -Mathf.Clamp(scroll.y, -360f, 360f));
                    it.zoomAnchor = p;
                }
            }

            if (kb != null)
            {
                if (kb.anyKey.wasPressedThisFrame && LastDevice == Device.Gamepad) { LastDevice = Device.Mouse; GamepadCursorVisible = false; }
                Vector2 axis = Vector2.zero;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) axis.y += 1;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) axis.y -= 1;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) axis.x -= 1;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) axis.x += 1;
                it.panAxis += axis;
                if (kb.eKey.isPressed || kb.equalsKey.isPressed || kb.numpadPlusKey.isPressed) it.zoomAxis += 1;
                if (kb.qKey.isPressed || kb.minusKey.isPressed || kb.numpadMinusKey.isPressed) it.zoomAxis -= 1;

                Key[] digits = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };
                for (int i = 0; i < digits.Length; i++) if (kb[digits[i]].wasPressedThisFrame) it.select = i;

                if (kb.spaceKey.wasPressedThisFrame)
                {
                    it.quickThrow = true;
                    // Space acts at the mouse cursor, even on the frame the keyboard takes over from a gamepad
                    if (mouse != null && LastDevice == Device.Mouse)
                    {
                        it.pointer = mouse.position.ReadValue();
                        it.pointerOverUI = IsOverUI(it.pointer);
                    }
                }
                if (kb.spaceKey.isPressed) it.quickHeld = true;
                if (kb.rKey.wasPressedThisFrame && Mouse.current != null)
                {
                    it.recall = true;
                    it.recallAt = LastDevice == Device.Gamepad ? GamepadCursor : Mouse.current.position.ReadValue();
                }
                if (kb.hKey.wasPressedThisFrame) it.heatwave = true;
                if (kb.tabKey.wasPressedThisFrame || kb.uKey.wasPressedThisFrame) it.constellation = true;
                if (kb.tKey.wasPressedThisFrame) it.relics = true;
                if (kb.escapeKey.wasPressedThisFrame) { it.pause = true; it.back = true; }
                if (kb.f11Key.wasPressedThisFrame || ((kb.leftAltKey.isPressed || kb.rightAltKey.isPressed) && kb.enterKey.wasPressedThisFrame)) it.fullscreen = true;
                if (kb.f12Key.wasPressedThisFrame) it.screenshot = true;
                if (kb.backquoteKey.wasPressedThisFrame) it.debugSpeed = true;
                if (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame || kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame) it.navKey = true;
                if (kb.commaKey.wasPressedThisFrame) it.cycle -= 1;
                if (kb.periodKey.wasPressedThisFrame) it.cycle += 1;
            }
        }

        void ReadTouch(ref Intent it)
        {
            if (!EnhancedTouchSupport.enabled) return;
            var touches = Touch.activeTouches;
            if (touches.Count == 0)
            {
                if (pinching) { pinching = false; it.panEnded = true; }
                if (touchAiming) { touchAiming = false; it.aimCancel = true; }
                return;
            }
            LastDevice = Device.Touch;
            GamepadCursorVisible = false;
            it.device = Device.Touch;

            if (touches.Count >= 2)
            {
                var a = touches[0]; var b = touches[1];
                Vector2 pa = a.screenPosition, pb = b.screenPosition;
                float dist = (pa - pb).magnitude;
                Vector2 mid = (pa + pb) * 0.5f;
                if (!pinching)
                {
                    pinching = true;
                    pinchDist = dist;
                    pinchMid = mid;
                    if (touchAiming) { touchAiming = false; it.aimCancel = true; touchAimId = -1; }
                }
                else
                {
                    if (pinchDist > 1f && dist > 1f) { it.zoomFactor *= pinchDist / dist; it.zoomAnchor = mid; }
                    it.panPixels += mid - pinchMid;
                    pinchDist = dist;
                    pinchMid = mid;
                }
                it.pointer = mid;
                return;
            }
            if (pinching)
            {
                // finger lifted out of a pinch: wait until all fingers are up before aiming again
                var t0 = touches[0];
                if (t0.phase == UnityEngine.InputSystem.TouchPhase.Ended || t0.phase == UnityEngine.InputSystem.TouchPhase.Canceled) { pinching = false; it.panEnded = true; }
                return;
            }

            var t = touches[0];
            it.pointer = t.screenPosition;
            it.pointerOverUI = IsOverUI(t.screenPosition);
            if (t.phase == UnityEngine.InputSystem.TouchPhase.Began)
            {
                if (!it.pointerOverUI)
                {
                    touchAiming = true;
                    touchAimId = t.touchId;
                    aimAnchor = t.screenPosition;
                    it.aimStart = true;
                }
            }
            if (touchAiming && t.touchId == touchAimId)
            {
                it.aimAnchor = aimAnchor;
                it.aimHeld = true;
                if (t.phase == UnityEngine.InputSystem.TouchPhase.Ended)
                {
                    it.aimRelease = true;
                    touchAiming = false;
                }
                else if (t.phase == UnityEngine.InputSystem.TouchPhase.Canceled)
                {
                    it.aimCancel = true;
                    touchAiming = false;
                }
            }
        }

        void ReadGamepad(ref Intent it, float dt)
        {
            var pad = Gamepad.current;
            if (pad == null) return;
            Vector2 ls = pad.leftStick.ReadValue();
            Vector2 rs = pad.rightStick.ReadValue();
            bool active = ls.sqrMagnitude > 0.04f || rs.sqrMagnitude > 0.04f || pad.buttonSouth.isPressed || pad.buttonEast.wasPressedThisFrame
                || pad.buttonWest.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame
                || pad.leftTrigger.ReadValue() > 0.2f || pad.rightTrigger.ReadValue() > 0.2f || pad.dpad.ReadValue().sqrMagnitude > 0.1f
                || pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame;
            if (active && LastDevice != Device.Gamepad)
            {
                LastDevice = Device.Gamepad;
                GamepadCursor = new Vector2(Screen.width / 2f, Screen.height / 2f);
            }
            if (LastDevice != Device.Gamepad) return;
            GamepadCursorVisible = true;
            it.device = Device.Gamepad;

            // cursor with acceleration; pushes the camera at the screen edge
            if (ls.sqrMagnitude > 0.02f)
            {
                padCursorSpeed = Mathf.Min(1f, padCursorSpeed + dt * 2.5f);
                float speed = Mathf.Lerp(380f, 1300f, padCursorSpeed) * Screen.height / 1080f;
                Vector2 v = ls * ls.magnitude * speed * dt;
                GamepadCursor += v;
                float m = 24f;
                Vector2 edge = Vector2.zero;
                if (GamepadCursor.x < m) edge.x = -1; else if (GamepadCursor.x > Screen.width - m) edge.x = 1;
                if (GamepadCursor.y < m) edge.y = -1; else if (GamepadCursor.y > Screen.height - m) edge.y = 1;
                it.panAxis += edge;
                GamepadCursor.x = Mathf.Clamp(GamepadCursor.x, m, Screen.width - m);
                GamepadCursor.y = Mathf.Clamp(GamepadCursor.y, m, Screen.height - m);
            }
            else padCursorSpeed = 0;
            it.pointer = GamepadCursor;
            it.pointerOverUI = IsOverUI(GamepadCursor);

            it.panAxis += rs;
            it.zoomAxis += pad.rightTrigger.ReadValue() - pad.leftTrigger.ReadValue();
            if (Mathf.Abs(it.zoomAxis) > 0.01f) it.zoomAnchor = GamepadCursor;

            it.scroll = rs.y;
            if (pad.buttonSouth.wasPressedThisFrame && it.pointerOverUI) it.padClick = true;
            if (pad.buttonSouth.wasPressedThisFrame && !it.pointerOverUI)
            {
                padAiming = true;
                aimAnchor = GamepadCursor;
                it.aimStart = true;
            }
            if (padAiming)
            {
                it.aimAnchor = aimAnchor;
                if (pad.buttonSouth.isPressed) it.aimHeld = true;
                else { it.aimRelease = true; padAiming = false; }
            }
            if (pad.buttonWest.wasPressedThisFrame) { it.recall = true; it.recallAt = GamepadCursor; }
            if (pad.buttonNorth.wasPressedThisFrame) it.constellation = true;
            if (pad.buttonEast.wasPressedThisFrame) it.back = true;
            if (pad.startButton.wasPressedThisFrame) it.pause = true;
            if (pad.selectButton.wasPressedThisFrame) it.relics = true;
            if (pad.leftShoulder.wasPressedThisFrame || pad.dpad.left.wasPressedThisFrame) it.cycle -= 1;
            if (pad.rightShoulder.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame) it.cycle += 1;
            if (pad.dpad.up.wasPressedThisFrame) it.heatwave = true;
            if (pad.dpad.down.wasPressedThisFrame) it.select = 7;
        }
    }
}
