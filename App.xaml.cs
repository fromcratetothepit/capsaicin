using System.Windows;
namespace Capsaicin;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        AppPaths.MigrateLegacyDataFolder(); // move the old StrugglzMedia library/caches before anything reads them
        base.OnStartup(e);
    }
}
