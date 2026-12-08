namespace HonorMagicBookHelper;

/// <summary>
/// The surface both windows put a group of settings on: a flat panel, a hairline border
/// and an inset.
///
/// The control panel and the driver window each used to build their own. The panel's was
/// a self-sizing flow of rows, the driver window's a docked panel whose height was
/// computed by hand from its header and its table, and the two had already drifted: the
/// padding was 12/8 on one side and 16/12/14 on the other, and the height rule existed
/// twice. A shared component makes the border, the inset and the way children are fitted
/// to the width one piece of code, while leaving the two call sites free to pass the
/// padding their own layout needs.
///
/// It is a <see cref="VerticalStack"/> with the exceptions a card has always had: a
/// description label takes the height its wrapped text needs, a switch row spans the full
/// width so its track can sit at the right edge, and buttons and numeric fields keep the
/// size they were given.
/// </summary>
internal sealed class Card : VerticalStack
{
    /// <summary>
    /// Marks a label whose height has to follow the wrapping of its text rather than the
    /// font: GDI measures a line with WordBreak and Chinese text wraps by characters, not
    /// by spaces, so a Label's MaximumSize is not enough.
    /// </summary>
    internal static readonly object DescriptionTag = new();

    private readonly Color _surface;

    internal Card(Padding padding, Color surface, Color border)
    {
        _surface = surface;
        BackColor = surface;
        // The margin is left to the caller: it is a distance in the parent's layout, and the
        // parent is the one that knows the scale it lays out in. The panel passes its own
        // section gap, the driver window docks the card and wants none.
        Padding = padding;
        Paint += (_, paint) =>
        {
            using var pen = new Pen(border);
            paint.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        };
        // Children created with the page background must blend with the card's surface
        // inside the card, otherwise rectangles appear around the captions.
        ControlAdded += (_, added) =>
        {
            if (added.Control is { } child)
                MatchSurface(child);
        };
    }

    /// <summary>The card of the control panel: the theme's surface and border.</summary>
    internal Card(int paddingX, int paddingY)
        : this(new Padding(paddingX, paddingY, paddingX, paddingY), AppTheme.Card, AppTheme.CardBorder)
    {
    }

    private void MatchSurface(Control control)
    {
        if (control.BackColor == AppTheme.Background)
            control.BackColor = _surface;
        foreach (Control child in control.Controls)
            MatchSurface(child);
    }

    /// <summary>
    /// The width a row of the card gets. Everything spans the card except the controls
    /// that have a size of their own, and the description labels, whose height follows the
    /// wrapping at the width they are given.
    /// </summary>
    protected override int FitChild(Control child, int available)
    {
        if (child is Label label && ReferenceEquals(label.Tag, DescriptionTag))
        {
            label.Width = available;
            var measured = TextRenderer.MeasureText(
                label.Text, label.Font, new Size(available, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.Left);
            var height = measured.Height + Metrics.Scale(this, Metrics.Space2);
            if (label.Height != height)
                label.Height = height;
            return available;
        }

        // Buttons, check boxes and numeric fields have a size of their own: stretching
        // them to the card width would make the whole row clickable. FlatSwitch is the
        // exception among the check boxes: its row spans the card so that the track can
        // sit at the right edge.
        if (child is not FlatSwitch && child is ButtonBase or NumericUpDown)
            return child.Width;

        return available;
    }
}
