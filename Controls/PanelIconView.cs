using System.ComponentModel;

namespace HonorMagicBookHelper;

/// <summary>
/// Paints a single <see cref="PanelIcon"/> and nothing else. Section headers and the
/// overview strips need an icon that participates in layout like a label does, and a
/// dedicated control keeps those call sites from deriving a throwaway control just to
/// override OnPaint.
/// </summary>
internal sealed class PanelIconView : Control
{
    private PanelIcon _icon;

    internal PanelIconView(PanelIcon icon)
    {
        _icon = icon;
        SetStyle(
            ControlStyles.UserPaint
            | ControlStyles.AllPaintingInWmPaint
            | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw,
            true);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal PanelIcon Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
                return;

            _icon = value;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs eventArgs)
    {
        eventArgs.Graphics.Clear(BackColor);
        PanelIcons.Draw(eventArgs.Graphics, Icon, ClientRectangle, ForeColor);
    }
}
