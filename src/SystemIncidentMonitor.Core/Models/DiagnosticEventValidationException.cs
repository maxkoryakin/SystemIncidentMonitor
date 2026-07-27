namespace SystemIncidentMonitor.Core.Models;

public sealed class DiagnosticEventValidationException : Exception
{
    public DiagnosticEventValidationException()
        : this(["The diagnostic event is invalid."])
    {
    }

    public DiagnosticEventValidationException(string message)
        : this([message])
    {
    }

    public DiagnosticEventValidationException(
        string message,
        Exception innerException)
        : base(message, innerException)
    {
        Errors = [message];
    }

    public DiagnosticEventValidationException(
        IReadOnlyList<string> errors)
        : base(CreateMessage(errors))
    {
        ArgumentNullException.ThrowIfNull(errors);
        Errors = errors.ToArray();
    }

    public IReadOnlyList<string> Errors { get; }

    private static string CreateMessage(IReadOnlyList<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        return errors.Count == 0
            ? "The diagnostic event is invalid."
            : string.Join(" ", errors);
    }
}
