namespace HonorMagicBookHelper;

/// <summary>
/// The eye-care interval, in whole hours. It may cross midnight (21:00 to 07:00), and
/// equal hours mean "all day" - the same rules the backlight schedule follows, so the two
/// schedules do not surprise a person in different ways.
/// </summary>
internal static class EyeCareSchedule
{
    internal static bool IsActive(DateTime now, int onHour, int offHour)
    {
        if (onHour == offHour)
            return true;

        return onHour < offHour
            ? now.Hour >= onHour && now.Hour < offHour
            : now.Hour >= onHour || now.Hour < offHour;
    }
}
