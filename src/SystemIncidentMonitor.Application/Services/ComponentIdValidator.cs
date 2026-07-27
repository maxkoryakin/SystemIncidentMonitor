using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Application.Services;

internal static class ComponentIdValidator
{
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            value.Length > DiagnosticEventSchema.MaximumCollectorIdLength)
        {
            return false;
        }

        bool previousWasSeparator = true;

        foreach (char character in value)
        {
            bool isSeparator = character is '-' or '.';

            if (isSeparator)
            {
                if (previousWasSeparator)
                {
                    return false;
                }

                previousWasSeparator = true;
                continue;
            }

            if (!char.IsAsciiLetterLower(character) &&
                !char.IsAsciiDigit(character))
            {
                return false;
            }

            previousWasSeparator = false;
        }

        return !previousWasSeparator;
    }
}
