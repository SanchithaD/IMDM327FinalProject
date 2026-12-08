// VR Rock Band — keyboard/mouse helper that works with BOTH Unity input backends.
// Projects set to "Input System Package (New)" throw if you call UnityEngine.Input, and
// projects set to "Input Manager (Old)" don't have the new package, so pick at compile time.
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
#endif

namespace VRRockBand
{
    public static class BandInput
    {
#if ENABLE_INPUT_SYSTEM
        static Key Map(KeyCode k)
        {
            switch (k)
            {
                case KeyCode.Alpha1: return Key.Digit1;
                case KeyCode.Alpha2: return Key.Digit2;
                case KeyCode.Alpha3: return Key.Digit3;
                case KeyCode.Alpha4: return Key.Digit4;
                case KeyCode.Space: return Key.Space;
                case KeyCode.Tab: return Key.Tab;
                case KeyCode.UpArrow: return Key.UpArrow;
                case KeyCode.DownArrow: return Key.DownArrow;
                case KeyCode.LeftShift: return Key.LeftShift;
                case KeyCode.RightShift: return Key.RightShift;
                case KeyCode.B: return Key.B;
                case KeyCode.H: return Key.H;
                case KeyCode.I: return Key.I;
                case KeyCode.P: return Key.P;
                case KeyCode.Q: return Key.Q;
                case KeyCode.S: return Key.S;
                case KeyCode.W: return Key.W;
                default: return Key.None;
            }
        }

        static KeyControl Control(KeyCode k)
        {
            Keyboard kb = Keyboard.current;
            Key key = Map(k);
            return kb == null || key == Key.None ? null : kb[key];
        }

        public static bool GetKeyDown(KeyCode k) { KeyControl c = Control(k); return c != null && c.wasPressedThisFrame; }
        public static bool GetKey(KeyCode k) { KeyControl c = Control(k); return c != null && c.isPressed; }
        public static Vector2 MousePosition => Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
        public static float ScrollY => Mouse.current != null ? Mouse.current.scroll.ReadValue().y / 120f : 0f;
        public static bool MouseHeld => Mouse.current != null && Mouse.current.leftButton.isPressed;
#else
        public static bool GetKeyDown(KeyCode k) => Input.GetKeyDown(k);
        public static bool GetKey(KeyCode k) => Input.GetKey(k);
        public static Vector2 MousePosition => new Vector2(Input.mousePosition.x, Input.mousePosition.y);
        public static float ScrollY => Input.mouseScrollDelta.y;
        public static bool MouseHeld => Input.GetMouseButton(0);
#endif
    }
}
