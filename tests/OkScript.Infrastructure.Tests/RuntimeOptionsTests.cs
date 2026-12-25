using OkScript.Application;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class RuntimeOptionsTests
{
    [Fact]
    public void Validate_RejectsMissingPythonExecutable()
    {
        var options = new RuntimeOptions
        {
            PythonExecutable = "",
            ProjectDirectory = "C:\\automation"
        };

        Assert.Throws<ArgumentException>(() => options.Validate());
    }

    [Fact]
    public void Validate_RejectsMissingProjectDirectory()
    {
        var options = new RuntimeOptions
        {
            PythonExecutable = "C:\\Python311\\python.exe",
            ProjectDirectory = " "
        };

        Assert.Throws<ArgumentException>(() => options.Validate());
    }

    [Fact]
    public void Validate_AcceptsRequiredPaths()
    {
        var options = new RuntimeOptions
        {
            PythonExecutable = "C:\\Python311\\python.exe",
            ProjectDirectory = "C:\\automation"
        };

        options.Validate();
    }
}
