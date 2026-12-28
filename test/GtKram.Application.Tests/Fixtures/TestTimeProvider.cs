namespace GtKram.Application.Tests.Fixtures;

public sealed class TestTimeProvider : TimeProvider
{
    public DateTimeOffset Now { get; set; }

    public override DateTimeOffset GetUtcNow() => Now;
}
