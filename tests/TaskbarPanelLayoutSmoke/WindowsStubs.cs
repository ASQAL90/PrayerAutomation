// Minimal non-WPF shims so the real placement math compiles and runs without Windows.
using System.Collections;

namespace System.Windows
{
    internal readonly struct Size : IEquatable<Size>
    {
        internal Size(double width, double height) { Width = width; Height = height; }
        internal double Width { get; }
        internal double Height { get; }
        public bool Equals(Size other) => Width == other.Width && Height == other.Height;
        public override bool Equals(object? obj) => obj is Size other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Width, Height);
        public static bool operator ==(Size left, Size right) => left.Equals(right);
        public static bool operator !=(Size left, Size right) => !left.Equals(right);
    }

    internal readonly struct Point
    {
        internal Point(double x, double y) { X = x; Y = y; }
        internal double X { get; }
        internal double Y { get; }
    }

    internal struct Rect
    {
        private bool _empty;

        internal Rect(double x, double y, double width, double height)
        {
            Left = x; Top = y; Width = width; Height = height; _empty = false;
        }

        private Rect(bool empty) { _empty = empty; Left = Top = Width = Height = 0; }

        internal static Rect Empty => new(true);

        internal double Left { get; private set; }
        internal double Top { get; private set; }
        internal double Width { get; private set; }
        internal double Height { get; private set; }
        internal double Right => Left + Width;
        internal double Bottom => Top + Height;
        internal Size Size => new(Width, Height);
        internal bool IsEmpty => _empty || Width <= 0 || Height <= 0;

        internal bool Equals(Rect other) =>
            _empty == other._empty && Left == other.Left && Top == other.Top &&
            Width == other.Width && Height == other.Height;

        internal bool Contains(Rect other) =>
            !other.IsEmpty && other.Left >= Left && other.Top >= Top &&
            other.Right <= Right && other.Bottom <= Bottom;

        internal bool IntersectsWith(Rect other) =>
            !IsEmpty && !other.IsEmpty && other.Left < Right && other.Right > Left &&
            other.Top < Bottom && other.Bottom > Top;

        internal void Offset(double dx, double dy)
        {
            if (_empty) return;
            Left += dx; Top += dy;
        }

        internal void Intersect(Rect other)
        {
            if (IsEmpty || other.IsEmpty)
            {
                _empty = true; Left = Top = Width = Height = 0;
                return;
            }
            double left = Math.Max(Left, other.Left);
            double top = Math.Max(Top, other.Top);
            double right = Math.Min(Right, other.Right);
            double bottom = Math.Min(Bottom, other.Bottom);
            if (right <= left || bottom <= top)
            {
                _empty = true; Left = Top = Width = Height = 0;
                return;
            }
            Left = left; Top = top; Width = right - left; Height = bottom - top;
        }
    }
}

namespace System.Windows.Automation
{
    internal enum TreeScope { Descendants }

    internal sealed class ControlType
    {
        internal string ProgrammaticName { get; } = "ControlType.Button";
        internal static readonly ControlType Button = new();
        internal static readonly ControlType Menu = new();
        internal static readonly ControlType MenuItem = new();
        internal static readonly ControlType ListItem = new();
        internal static readonly ControlType TabItem = new();
        internal static readonly ControlType Edit = new();
        internal static readonly ControlType ComboBox = new();
        internal static readonly ControlType CheckBox = new();
        internal static readonly ControlType Hyperlink = new();
        internal static readonly ControlType Image = new();
        internal static readonly ControlType Text = new();
    }

    internal class Condition { }

    internal sealed class ElementNotAvailableException : Exception { }

    internal sealed class PropertyCondition : Condition
    {
        internal PropertyCondition(object property, object value) { }
    }

    internal sealed class OrCondition : Condition
    {
        internal OrCondition(Condition[] conditions) { }
    }

    internal sealed class AutomationElementCollection : IEnumerable<AutomationElement>
    {
        public IEnumerator<AutomationElement> GetEnumerator() => Enumerable.Empty<AutomationElement>().GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal sealed class AutomationElement
    {
        internal static object ControlTypeProperty { get; } = new();
        internal static object AutomationIdProperty { get; } = new();
        internal sealed class AutomationElementInformation
        {
            internal int ProcessId { get; }
            internal bool IsOffscreen { get; }
            internal System.Windows.Rect BoundingRectangle { get; }
            internal ControlType ControlType { get; } = ControlType.Button;
            internal string ClassName { get; } = "";
            internal string AutomationId { get; } = "";
            internal string Name { get; } = "";
        }
        internal AutomationElementInformation Current { get; } = new();
        internal static AutomationElement FromHandle(IntPtr handle) => new();
        internal AutomationElementCollection FindAll(TreeScope scope, Condition condition) => new();
        internal AutomationElement? FindFirst(TreeScope scope, Condition condition) => null;
    }
}
