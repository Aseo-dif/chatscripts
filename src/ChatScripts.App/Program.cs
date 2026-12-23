using Velopack;

namespace ChatScripts.App;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        // Двойной щелчок по ChatScripts.exe внутри zip: Windows распаковывает архив во временную папку и запускает оттуда.
        // Шаблоны сохранились бы во временной папке и пропали — просим сначала распаковать архив.
        if (Infrastructure.AppPaths.IsRunningFromArchive())
        {
            System.Windows.MessageBox.Show(Localization.Loc.Get("Startup_RunFromArchive"), "ChatScripts",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            return;
        }

        // Velopack — первым: при установке, обновлении и удалении он запускает exe с особыми аргументами,
        // выполняет свои шаги и завершает процесс. Скачанное ранее обновление здесь же ставится до запуска окна.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => Services.StartupService.RemoveEntry())
            .Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
