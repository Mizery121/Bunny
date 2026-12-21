using System.Windows;
using BunnyApp.Data;

namespace BunnyApp;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            // Подготовка локальной БД SQLite средствами ADO.NET:
            // 1) создаём таблицы, если файла БД ещё нет;
            // 2) заполняем демонстрационными данными пустую базу.
            BunnyDb.EnsureCreated();
            SeedData.EnsureSeeded();
        }
        catch (Exception ex)
        {
            try
            {
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(AppPaths.DataDirectory, "startup_error.log"),
                    DateTime.Now + Environment.NewLine + ex);
            }
            catch
            {
                // Лог не критичен для работы приложения.
            }

            MessageBox.Show(
                "Не удалось подготовить локальную базу данных:\n" + ex.Message,
                "Bunny",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}
