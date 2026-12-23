using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BunnyApp.Data;

namespace BunnyApp.Services;

/// <summary>
/// Хранение и загрузка фотографии профиля. Выбранный файл приводится к PNG
/// (не больше 512 px по большей стороне) и сохраняется в
/// %LocalAppData%\BunnyStudy\avatars\user_{id}.png; в таблице Users хранится
/// относительный путь к файлу, поэтому база и папка данных переносимы вместе.
/// </summary>
public static class AvatarService
{
    public const int MaxDimension = 512;
    public const long MaxFileBytes = 20 * 1024 * 1024;
    private const string FolderName = "avatars";

    /// <summary>Импортирует выбранное изображение и возвращает относительный путь для БД.</summary>
    public static string Import(int userId, string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            throw new InvalidOperationException("Файл изображения не найден.");

        var info = new FileInfo(sourcePath);
        if (info.Length > MaxFileBytes)
            throw new InvalidOperationException("Файл больше 20 МБ. Выберите изображение поменьше.");

        BitmapSource frame;
        try
        {
            using var stream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
                throw new InvalidOperationException("Пустой файл изображения.");
            frame = decoder.Frames[0];
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException("Не удалось открыть изображение. Поддерживаются PNG, JPG, BMP, GIF и TIFF.");
        }

        // Уменьшаем большие фотографии, чтобы не раздувать папку данных.
        var scale = Math.Min(1.0, (double)MaxDimension / Math.Max(frame.PixelWidth, frame.PixelHeight));
        BitmapSource sized = frame;
        if (scale < 1.0)
            sized = new TransformedBitmap(frame, new ScaleTransform(scale, scale));

        var normalized = new FormatConvertedBitmap(sized, PixelFormats.Pbgra32, null, 0);

        Directory.CreateDirectory(AppPaths.AvatarsDirectory);
        var fileName = $"user_{userId}.png";
        var target = Path.Combine(AppPaths.AvatarsDirectory, fileName);
        var temp = target + ".tmp";

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(normalized));
        using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            encoder.Save(output);

        File.Move(temp, target, overwrite: true);
        return Path.Combine(FolderName, fileName);
    }

    /// <summary>Полный путь к существующему файлу фото или null.</summary>
    public static string? Resolve(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return null;

        var path = Path.Combine(AppPaths.DataDirectory, relativePath);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Кисть-фото для круглого аватара; null, если фото нет или файл не читается.</summary>
    public static ImageBrush? CreateBrush(string? relativePath)
    {
        var path = Resolve(relativePath);
        if (path is null)
            return null;

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.DecodePixelWidth = MaxDimension;
            image.EndInit();
            image.Freeze();

            var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            return brush;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Удаляет файл фотографии с диска (если он есть).</summary>
    public static void Remove(string? relativePath)
    {
        var path = Resolve(relativePath);
        if (path is null)
            return;

        try
        {
            File.Delete(path);
        }
        catch
        {
            // Файл может быть занят другим экземпляром приложения — не критично.
        }
    }
}
