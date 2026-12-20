using Nala.Tests.Support;

namespace Nala.Tests.Api;

[Category("Component")]
public class MissingConnectionTests
{
    [Test]
    public async Task Startup_fails_with_clear_error_when_connection_string_missing()
    {
        await using var factory = new NalaApiFactory(connectionString: null);

        var error = Assert.Catch(() => factory.Start());

        var messages = Flatten(error).Select(e => e.Message);
        Assert.That(messages, Has.Some.Contains(NalaApiFactory.ConnectionStringVariable));
    }

    private static IEnumerable<Exception> Flatten(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
        {
            yield return e;
        }
    }
}
