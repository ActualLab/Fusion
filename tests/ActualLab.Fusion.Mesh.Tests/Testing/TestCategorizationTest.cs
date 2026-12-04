using ActualLab.Tests.Testing;

namespace ActualLab.Fusion.Mesh.Tests.Testing;

public class TestCategorizationTest
{
    [Fact]
    public void TestClassesShouldFollowCategorizationRules()
    {
        // act
        var violations = TestCategorizationChecker.GetViolations(typeof(TestCategorizationTest).Assembly);

        // assert
        violations.Should().BeEmpty();
    }
}
