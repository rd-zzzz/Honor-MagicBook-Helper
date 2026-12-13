namespace HonorMagicBookHelper;

/// <summary>
/// The semantic colour a group of choices, a meter or an action button is drawn with.
/// Call sites choose a tone and never a colour: the palette can then change in one place,
/// and no page can give a colour a meaning of its own.
/// </summary>
internal enum Tone
{
    /// <summary>Selected, applied, the primary action. The default.</summary>
    Accent,
    /// <summary>An option that switches the thing off.</summary>
    Muted,
    /// <summary>The low or informational end of a scale.</summary>
    Info,
    /// <summary>The high end of a scale, something to notice.</summary>
    Caution,
    /// <summary>A failure, or an action that asks for confirmation first.</summary>
    Danger
}
