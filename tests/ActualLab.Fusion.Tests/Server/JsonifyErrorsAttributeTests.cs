namespace ActualLab.Fusion.Tests.Server;

public class JsonifyErrorsAttributeTests
{
    [Fact]
    public void OnException_Should_Log()
    {
        // arrange
        var expectedMessage = "A";
        var exceptionContextFixture = new ExceptionContextFixture().WithException(expectedMessage);
        var exceptionContext = exceptionContextFixture.Create();
        var jsonifyErrorsFixture = new JsonifyErrorsAttributeFixture();

        // act
        _ = jsonifyErrorsFixture.OnExceptionAsync(exceptionContext);

        // assert
        exceptionContextFixture.VerifyLogError(expectedMessage);
    }

    [Fact]
    public void OnException_Should_RewriteErrorsIfSet()
    {
        // arrange
        var exceptionContextFixture = new ExceptionContextFixture();
        var exceptionContext = exceptionContextFixture.Create();
        var jsonifyErrorsFixture = new JsonifyErrorsAttributeFixture();

        // act
        _ = jsonifyErrorsFixture.OnExceptionAsync(exceptionContext);
    }
}
