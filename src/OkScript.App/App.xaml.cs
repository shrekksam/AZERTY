using System.Windows;
using OkScript.App.Composition;
using OkScript.App.Views;

namespace OkScript.App;

public partial class App : System.Windows.Application
{
    public AppComposition? Composition { get; private set; }

    public static AppComposition? ActiveComposition => (System.Windows.Application.Current as App)?.Composition;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var composition = new AppComposition();
        Composition = composition;
        try
        {
            await composition.StartAsync();
        }
        catch (Exception ex)
        {
            composition.LogError("composition", "Initialisation applicative impossible : " + ex.Message, ex);
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        var composition = Composition;
        if (composition is not null)
        {
            try { composition.StopAsync().GetAwaiter().GetResult(); }
            catch (Exception ex)
            {
                composition.LogWarning("composition", "Arret applicatif incomplet : " + ex.Message, ex);
            }
        }
        base.OnExit(e);
    }
}
