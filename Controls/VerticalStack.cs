using System.ComponentModel;

namespace HonorMagicBookHelper;

/// <summary>
/// Stacks its children from top to bottom, each fitted to the inner width, and takes its
/// own height from them.
///
/// The pages used to be a FlowLayoutPanel whose children were fitted by hand: every add
/// and every resize walked the children and pinned their width through a MinimumSize and
/// a MaximumSize set to the same value. The pinning was the only thing stopping an
/// AutoSize card from collapsing to the width of its longest caption, and it was
/// repeated in three places - on add, on resize, and inside the card itself. A layout
/// that has to be told the width three times is a layout that breaks the first time one
/// of the three is forgotten.
///
/// This control owns the whole rule: a child is as wide as the stack minus its own
/// margins, the children follow each other with their margins in between, and the stack
/// is exactly as tall as they need. Nothing here depends on AutoSize, so an AutoSize
/// child cannot shrink underneath the width it was given.
///
/// Not sealed because <see cref="Card"/> extends it with the exceptions a card needs.
/// </summary>
internal class VerticalStack : Panel
{
    private bool _arranging;

    internal VerticalStack()
    {
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    /// <summary>
    /// The narrowest a child may become, in design points. A stack of cards and a card of
    /// rows want different floors - a page must stay usable when the window is narrowed,
    /// while a row inside a card may be squeezed further before it stops being a row.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int MinimumChildWidth { get; set; } = Metrics.MinChildWidth;

    /// <summary>
    /// The width a child gets, and the place to change its height when that depends on the
    /// width. The default is the full inner width; <see cref="Card"/> overrides it for the
    /// rows that keep a size of their own.
    /// </summary>
    protected virtual int FitChild(Control child, int available) => available;

    /// <summary>
    /// Fits every child to the inner width, stacks them and takes the resulting height.
    /// Called for every change that can affect the layout; safe to call at any time.
    /// </summary>
    internal void Arrange()
    {
        if (_arranging || IsDisposed || (IsHandleCreated && !Visible))
            return;

        _arranging = true;
        try
        {
            var inner = ClientSize.Width - Padding.Horizontal;
            var floor = Metrics.Scale(this, MinimumChildWidth);
            var top = Padding.Top;
            foreach (Control child in Controls)
            {
                // A hidden child takes no space, the way it takes none in a flow layout.
                if (!child.Visible)
                    continue;

                var available = Math.Max(floor, inner - child.Margin.Horizontal);
                var width = FitChild(child, available);
                if (child.Width != width)
                {
                    child.Width = width;
                    // An AutoSize child recomputes its own width from its contents on the
                    // next layout pass. The two bounds say what the stack decided; the
                    // height must stay free, and it has to be spelled out: a maximum of
                    // zero is a real maximum and clamps the child to nothing.
                    if (child.AutoSize)
                    {
                        child.MinimumSize = new Size(width, 0);
                        child.MaximumSize = new Size(width, int.MaxValue);
                    }
                }

                var left = Padding.Left + child.Margin.Left;
                var childTop = top + child.Margin.Top;
                if (child.Left != left || child.Top != childTop)
                    child.Location = new Point(left, childTop);
                top = childTop + child.Height + child.Margin.Bottom;
            }

            var height = top + Padding.Bottom;
            if (Height != height)
                Height = height;
        }
        finally
        {
            _arranging = false;
        }
    }

    protected override void OnControlAdded(ControlEventArgs eventArgs)
    {
        base.OnControlAdded(eventArgs);
        if (eventArgs.Control is { } added)
        {
            added.SizeChanged += OnChildChanged;
            added.VisibleChanged += OnChildChanged;
        }

        Arrange();
    }

    protected override void OnControlRemoved(ControlEventArgs eventArgs)
    {
        if (eventArgs.Control is { } removed)
        {
            removed.SizeChanged -= OnChildChanged;
            removed.VisibleChanged -= OnChildChanged;
        }

        base.OnControlRemoved(eventArgs);
        Arrange();
    }

    protected override void OnLayout(LayoutEventArgs eventArgs)
    {
        base.OnLayout(eventArgs);
        Arrange();
    }

    protected override void OnVisibleChanged(EventArgs eventArgs)
    {
        base.OnVisibleChanged(eventArgs);
        if (Visible)
            Arrange();
    }

    protected override void OnSizeChanged(EventArgs eventArgs)
    {
        base.OnSizeChanged(eventArgs);
        Arrange();
    }

    /// <summary>
    /// A second pass once the handle exists. Until then <see cref="Control.DeviceDpi"/> is
    /// the default 96, so anything measured during construction - the height of a wrapped
    /// description above all - was computed for the wrong scale and has to be redone.
    /// </summary>
    protected override void OnHandleCreated(EventArgs eventArgs)
    {
        base.OnHandleCreated(eventArgs);
        Arrange();
    }

    private void OnChildChanged(object? sender, EventArgs eventArgs) => Arrange();
}
