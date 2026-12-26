using OkScript.ControlApi.Configuration;

namespace OkScript.ControlApi;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            var options = ControlApiOptions.FromEnvironment();
            var security = ApiSecurityOptions.FromEnvironment();
            await using var app = ControlApiHost.Create(options, security);
            await app.RunAsync();
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Console.Error.WriteLine("Configuration API invalide : " + ex.Message);
            return 1;
        }
    }
}
