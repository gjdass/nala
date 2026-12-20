using System.Reflection;

namespace Nala.Tests;

[Category("Unit")]
public class TestSelectionTests
{
    [Test]
    public void Every_fixture_has_one_selection_and_only_Postgres_tests_share_database_setup()
    {
        var types = typeof(TestSelectionTests).Assembly.GetTypes();
        var fixtures = types.Where(t => t.GetMethods().Any(m => m.IsDefined(typeof(TestAttribute))
            || m.IsDefined(typeof(TestCaseAttribute)) || m.IsDefined(typeof(TestCaseSourceAttribute))));
        var invalid = fixtures.Where(type =>
        {
            var groups = type.GetCustomAttributes<CategoryAttribute>().Select(a => a.Name).ToArray();
            return type.GetMethods().Any(m => m.IsDefined(typeof(CategoryAttribute)))
                || groups.Length != 1 || groups[0] is not ("Unit" or "Component" or "Postgres" or "Integration")
                || (groups[0] == "Postgres") != type.Namespace!.StartsWith("Nala.Tests.Postgres", StringComparison.Ordinal);
        });
        Assert.That(invalid.Select(t => t.Name), Is.Empty);
        Assert.That(types.Where(t => t.IsDefined(typeof(SetUpFixtureAttribute))).Select(t => t.Namespace),
            Is.EqualTo(new[] { "Nala.Tests.Postgres" }));
    }
}
