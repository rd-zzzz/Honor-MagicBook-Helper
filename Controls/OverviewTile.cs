using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace HonorMagicBookHelper;

/// <summary>
/// One tile of the overview. A plain panel with a hand cursor was enough for the mouse, but
/// the tiles are the only way into four of the pages and could not be reached with Tab at
/// all. The tile stays the same panel; it only becomes focusable, answers Enter and Space,
/// and draws a focus frame so the keyboard has something to show.
/// </summary>
internal sealed class OverviewTile : Panel
{
    /// <summary>What a click on the tile does; the keyboard path calls the same action.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action? Activate { get; set; }

    internal OverviewTile()
    {
        SetStyle(
            ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,
            true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
    }

    protected override bool IsInputKey(Keys keyData)
        => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs eventArgs)
    {
        if (eventArgs.KeyCode is Keys.Enter or Keys.Space)
        {
            eventArgs.Handled = true;
            Activate?.Invoke();
            return;
        }

        base.OnKeyDown(eventArgs);
    }

    protected override void OnGotFocus(EventArgs eventArgs)
    {
        base.OnGotFocus(eventArgs);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs eventArgs)
    {
        base.OnLostFocus(eventArgs);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs eventArgs)
    {
        base.OnPaint(eventArgs);
        if (!Focused || Width < 4 || Height < 4)
            return;

        using var pen = new Pen(AppTheme.Accent)
        {
            DashStyle = DashStyle.Dot
        };
        eventArgs.Graphics.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
    }
}