using System.Security.Cryptography;
using System.Text;
using OkScript.Infrastructure.Diagnostics;
using OkScript.Infrastructure.Security;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class SecurityTests
{
    // ---- DPAPI ------------------------------------------------------------

    [Fact]
    public void Dpapi_RoundTrip_RestoresPlaintext()
    {
        if (!OperatingSystem.IsWindows()) return;
        var protector = new DpapiSecretProtector(Encoding.UTF8.GetBytes("okscript-test"));
        var plaintext = Encoding.UTF8.GetBytes("jeton-secret-1234");

        var protectedBytes = protector.Protect(plaintext);
        var restored = protector.Unprotect(protectedBytes);

        Assert.NotEqual(plaintext, protectedBytes);
        Assert.Equal(plaintext, restored);
    }

    [Fact]
    public void Dpapi_TamperedData_ThrowsCryptographicException()
    {
        if (!OperatingSystem.IsWindows()) return;
        var protector = new DpapiSecretProtector();
        var protectedBytes = protector.Protect(Encoding.UTF8.GetBytes("secret"));
        protectedBytes[^1] ^= 0xFF;

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(protectedBytes));
    }

    [Fact]
    public void Dpapi_WrongContextEntropy_ThrowsCryptographicException()
    {
        if (!OperatingSystem.IsWindows()) return;
        var producer = new DpapiSecretProtector(Encoding.UTF8.GetBytes("contexte-A"));
        var consumer = new DpapiSecretProtector(Encoding.UTF8.GetBytes("contexte-B"));
        var protectedBytes = producer.Protect(Encoding.UTF8.GetBytes("secret"));

        Assert.ThrowsAny<CryptographicException>(() => consumer.Unprotect(protectedBytes));
    }

    [Fact]
    public void Dpapi_RejectsEmptyInput()
    {
        var protector = new DpapiSecretProtector();
        Assert.Throws<ArgumentException>(() => protector.Protect([]));
        Assert.Throws<CryptographicException>(() => protector.Unprotect([]));
    }

    // ---- secret store -----------------------------------------------------

    [Fact]
    public async Task SecretStore_PersistsProtectedSecretsAcrossInstances()
    {
        if (!OperatingSystem.IsWindows()) return;
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "secrets.dat");
            var protector = new DpapiSecretProtector(Encoding.UTF8.GetBytes("store"));
            var store = new SecretStore(path, protector);

            await store.SetAsync("mcp-token", "super-secret-token");
            await store.SetAsync("other", "value-2");

            var raw = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("super-secret-token", raw);
            Assert.DoesNotContain("value-2", raw);
            Assert.Contains("mcp-token", raw);

            var reopened = new SecretStore(path, protector);
            Assert.Equal("super-secret-token", await reopened.TryGetAsync("mcp-token"));
            Assert.Equal(new[] { "mcp-token", "other" }, await reopened.ListNamesAsync());
            Assert.True(await reopened.RemoveAsync("other"));
            Assert.False(await reopened.RemoveAsync("other"));
            Assert.Null(await reopened.TryGetAsync("other"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task SecretStore_WrongEntropyOrTamperedValue_ReturnsNull()
    {
        if (!OperatingSystem.IsWindows()) return;
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "secrets.dat");
            var store = new SecretStore(path, new DpapiSecretProtector(Encoding.UTF8.GetBytes("A")));
            await store.SetAsync("token", "secret-value");

            var other = new SecretStore(path, new DpapiSecretProtector(Encoding.UTF8.GetBytes("B")));
            Assert.Null(await other.TryGetAsync("token"));

            var json = await File.ReadAllTextAsync(path);
            var tampered = json.Replace("\"token\":\"", "\"token\":\"AAAA");
            await File.WriteAllTextAsync(path, tampered);
            var corrupted = new SecretStore(path, new DpapiSecretProtector(Encoding.UTF8.GetBytes("A")));
            Assert.Null(await corrupted.TryGetAsync("token"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task SecretStore_RejectsInvalidNameAndCorruptFile()
    {
        if (!OperatingSystem.IsWindows()) return;
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "secrets.dat");
            var store = new SecretStore(path, new DpapiSecretProtector());
            await Assert.ThrowsAsync<ArgumentException>(() => store.SetAsync("nom invalide/../x", "v"));
            await Assert.ThrowsAsync<ArgumentException>(() => store.SetAsync("ok", string.Empty));

            await File.WriteAllTextAsync(path, "{ pas du json");
            var corrupt = new SecretStore(path, new DpapiSecretProtector());
            await Assert.ThrowsAsync<InvalidDataException>(() => corrupt.TryGetAsync("ok"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    // ---- redaction --------------------------------------------------------

    [Theory]
    [InlineData("Authorization: Bearer abc.def-123_XYZ", "abc.def-123_XYZ")]
    [InlineData("token=mon-token-secret", "mon-token-secret")]
    [InlineData("password: hunter2", "hunter2")]
    [InlineData("{\"api_key\": \"k-123456\", \"name\": \"demo\"}", "k-123456")]
    [InlineData("{\"token\":\"tok-999\"}", "tok-999")]
    [InlineData("http://user:pass123@localhost:8080/mcp", "pass123")]
    public void Redactor_MasksSecretValues(string input, string secret)
    {
        var redactor = new SensitiveDataRedactor();

        var output = redactor.Redact(input);

        Assert.DoesNotContain(secret, output);
        Assert.Contains("[REDACTED]", output);
    }

    [Fact]
    public void Redactor_KeepsNonSecretText_AndRedactsExceptionText()
    {
        var redactor = new SensitiveDataRedactor();
        Assert.Equal("Connexion MCP établie : 12 outils.", redactor.Redact("Connexion MCP établie : 12 outils."));

        Exception error;
        try { throw new InvalidOperationException("Echec avec token=abc123 et Bearer zzz.999"); }
        catch (Exception ex) { error = ex; }
        var text = redactor.RedactException(error);
        Assert.DoesNotContain("abc123", text);
        Assert.DoesNotContain("zzz.999", text);
        Assert.Contains("InvalidOperationException", text);
        Assert.Contains("[REDACTED]", text);
    }

    [Fact]
    public void DiagnosticLogger_UsesCentralizedRedaction()
    {
        var directory = CreateTempDirectory();
        try
        {
            var logger = new DiagnosticLogger(directory);
            logger.Write(DiagnosticLevel.Warning, "test", "Authorization: Bearer top-secret-value; password=p@ss");

            var raw = File.ReadAllText(logger.CurrentLogPath);
            Assert.DoesNotContain("top-secret-value", raw);
            Assert.DoesNotContain("p@ss", raw);
            Assert.Contains("[REDACTED]", raw);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    // ---- path validation --------------------------------------------------

    [Fact]
    public void Paths_AllowOnlyNormalizedPathsInsideAllowedRoots()
    {
        var root = Path.Combine(Path.GetTempPath(), "okscript-allowed");
        var sibling = root + "-evil";
        var validator = new PathValidationService([root]);

        Assert.True(validator.IsAllowed(Path.Combine(root, "flows", "demo.json")));
        Assert.True(validator.IsAllowed(root));
        Assert.Equal(Path.Combine(root, "flows", "demo.json"), validator.EnsureAllowed("  \"" + Path.Combine(root, "flows", "demo.json") + "\" "));
        Assert.False(validator.IsAllowed(Path.Combine(root, "..", "secret.txt")));
        Assert.False(validator.IsAllowed(Path.Combine(sibling, "secret.txt")));
        Assert.False(validator.IsAllowed("flows/demo.json"));
        Assert.False(validator.IsAllowed(""));
        Assert.False(validator.IsAllowed(null));
        Assert.Throws<UnauthorizedAccessException>(() => validator.EnsureAllowed(Path.Combine(root, "..", "secret.txt")));
        Assert.Throws<ArgumentException>(() => new PathValidationService([]));
    }

    // ---- command validation -----------------------------------------------

    [Fact]
    public void Commands_AllowValidatedAdbAndLdPlayerCommands()
    {
        var validator = new CommandValidationService();

        Assert.True(validator.Validate("adb.exe", ["-s", "emulator-5554", "shell", "input", "tap", "100", "200"]).IsAllowed);
        Assert.True(validator.Validate(@"C:\LDPlayer\LDPlayer9\adb.exe", ["-s", "emulator-5554", "shell", "screencap", "-p", "/sdcard/a.png"]).IsAllowed);
        Assert.True(validator.Validate("ldconsole.exe", ["launch", "0"]).IsAllowed);
    }

    [Theory]
    [InlineData("cmd.exe", new[] { "/c", "dir" })]
    [InlineData("powershell.exe", new[] { "-Command", "Get-Process" })]
    [InlineData("adb.exe", new[] { "shell", "input", "tap", "1", "1" })]
    [InlineData("adb.exe", new[] { "-s", "-d", "shell" })]
    [InlineData("adb.exe", new[] { "-s", "emulator-5554", "shell", "rm", "-rf", "/sdcard" })]
    [InlineData("adb.exe", new[] { "-s", "emulator-5554", "shell", "reboot" })]
    [InlineData("adb.exe", new[] { "-s", "emulator-5554", "shell", "echo", "a;b" })]
    [InlineData("adb.exe", new[] { "-s", "emulator-5554", "shell", "pm", "uninstall", "com.app" })]
    [InlineData("ldconsole.exe", new[] { "run", "0", "|", "calc" })]
    public void Commands_DenyForbiddenExecutablesMissingSerialAndInjectedTokens(string executable, string[] arguments)
    {
        var validator = new CommandValidationService();

        var result = validator.Validate(executable, arguments);

        Assert.False(result.IsAllowed);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
        Assert.Throws<UnauthorizedAccessException>(() => validator.EnsureAllowed(executable, arguments));
    }

    [Fact]
    public void Commands_DenyMissingArgumentsOrExecutable()
    {
        var validator = new CommandValidationService();
        Assert.False(validator.Validate("", ["x"]).IsAllowed);
        Assert.False(validator.Validate("adb.exe", null).IsAllowed);
        Assert.False(validator.Validate("adb.exe", ["-s", "emulator-5554", null!]).IsAllowed);
    }

    // ---- policy -----------------------------------------------------------

    [Fact]
    public void Policy_DefaultsToPreviewAndDisablesArbitraryCode()
    {
        var policy = new SecurityPolicy();
        policy.Validate();

        Assert.True(policy.PreviewMode);
        Assert.False(policy.AllowRealTactileActions);
        Assert.False(policy.AllowArbitraryCode);
        Assert.False(policy.IsRealExecutionAllowed);

        var root = Path.Combine(Path.GetTempPath(), "okscript-policy");
        var execution = new ScriptExecutionPolicy(policy, new PathValidationService([root]), new CommandValidationService());
        var script = Path.Combine(root, "task.py");

        Assert.Equal(script, execution.EnsureScriptAllowed(script, ScriptKind.PythonTask));
        var denied = Assert.Throws<UnauthorizedAccessException>(() => execution.EnsureScriptAllowed(script, ScriptKind.RunCode));
        Assert.Contains("Permission insuffisante", denied.Message);
        Assert.Throws<UnauthorizedAccessException>(() => execution.EnsureScriptAllowed(Path.Combine(root, "..", "task.py"), ScriptKind.PythonTask));
        Assert.Throws<UnauthorizedAccessException>(() => execution.EnsureRealExecutionAllowed());
        Assert.Throws<UnauthorizedAccessException>(() => execution.EnsureCommandAllowed("cmd.exe", ["/c", "dir"]));
        execution.EnsureCommandAllowed("adb.exe", ["-s", "emulator-5554", "shell", "input", "keyevent", "3"]);
    }

    [Fact]
    public void Policy_RealExecutionAndArbitraryCodeRequireExplicitAllow()
    {
        var policy = new SecurityPolicy { PreviewMode = false, AllowRealTactileActions = true, AllowArbitraryCode = true };
        policy.Validate();

        Assert.True(policy.IsRealExecutionAllowed);
        var root = Path.Combine(Path.GetTempPath(), "okscript-policy");
        var execution = new ScriptExecutionPolicy(policy, new PathValidationService([root]), new CommandValidationService());
        execution.EnsureRealExecutionAllowed();
        Assert.Equal(Path.Combine(root, "x.py"), execution.EnsureScriptAllowed(Path.Combine(root, "x.py"), ScriptKind.RunCode));
    }

    [Fact]
    public void Policy_RejectsContradictoryOrInvalidDuration()
    {
        Assert.Throws<InvalidOperationException>(() => new SecurityPolicy { PreviewMode = true, AllowRealTactileActions = true }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new SecurityPolicy { MaxScriptDurationSeconds = 0 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new SecurityPolicy { MaxScriptDurationSeconds = 100_000 }.Validate());
    }

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "okscript-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
