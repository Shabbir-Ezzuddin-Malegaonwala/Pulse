namespace Pulse.Web.Management;

public sealed record FieldError(string Field, string Message);

public sealed record SaveResult(IReadOnlyList<FieldError> Errors)
{
    public static readonly SaveResult Ok = new([]);

    public bool Succeeded => Errors.Count == 0;

    public static SaveResult Failed(string field, string message) => new([new FieldError(field, message)]);
}
