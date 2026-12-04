using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DraftAssistant.Application.Carnival;
using DraftAssistant.Infrastructure.Capture;
using DraftAssistant.Infrastructure.Vision;
using OpenCvSharp;

namespace DraftAssistant.Infrastructure.Carnival;

/// <summary>
/// Настройки «Балагана» в отдельном файле carnival.json (не в settings.json: публичная версия программы
/// при сохранении своих настроек не трогает этот файл). Ключ API шифруется DPAPI — прочитать его можно
/// только под этим же пользователем Windows на этом компьютере.
/// </summary>
public sealed class CarnivalSettingsStore(string userDirectory)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DotaDraftAssistant.Carnival");

    private string PathJson => Path.Combine(userDirectory, "carnival.json");

    public CarnivalSettings Current { get; private set; } = new();

    public event EventHandler? Changed;

    public static CarnivalSettingsStore Load(string userDirectory)
    {
        var store = new CarnivalSettingsStore(userDirectory);
        try
        {
            if (File.Exists(store.PathJson))
            {
                var file = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(store.PathJson), Json);
                if (file is not null)
                {
                    store.Current = file.Settings ?? new CarnivalSettings();
                    store.Current.ApiKey = Unprotect(file.ProtectedKey);
                }
            }
        }
        catch (Exception)
        {
            store.Current = new CarnivalSettings();
        }
        return store;
    }

    public void Save()
    {
        Directory.CreateDirectory(userDirectory);
        var copy = JsonSerializer.Deserialize<CarnivalSettings>(JsonSerializer.Serialize(Current, Json), Json)!;
        copy.ApiKey = "";
        var file = new FileModel { Settings = copy, ProtectedKey = Protect(Current.ApiKey) };
        File.WriteAllText(PathJson, JsonSerializer.Serialize(file, Json));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static string Protect(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "";
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(bytes);
    }

    private static string Unprotect(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception)
        {
            return "";
        }
    }

    private sealed class FileModel
    {
        public CarnivalSettings? Settings { get; set; }
        public string? ProtectedKey { get; set; }
    }
}

/// <summary>Гайд по режиму: своя копия пользователя (если есть) важнее встроенной.</summary>
public sealed class CarnivalGuide(string builtInPath, string userPath)
{
    public string UserPath => userPath;

    public string Read()
    {
        try
        {
            if (File.Exists(userPath)) return File.ReadAllText(userPath);
            if (File.Exists(builtInPath)) return File.ReadAllText(builtInPath);
        }
        catch (IOException) { }
        return "";
    }

    /// <summary>Создать свою копию гайда для правки (если её ещё нет) и вернуть путь к ней.</summary>
    public string EnsureUserCopy()
    {
        if (!File.Exists(userPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(userPath)!);
            if (File.Exists(builtInPath)) File.Copy(builtInPath, userPath);
            else File.WriteAllText(userPath, "# Мои заметки по «Балагану безумия»\n");
        }
        return userPath;
    }
}

/// <summary>Снимок всего окна Dota в JPEG, уменьшенный до 1568 px по длинной стороне (больше модели не нужно).</summary>
public static class CarnivalScreenshot
{
    public const int MaxSide = 1568;

    public static byte[]? Capture(IScreenCaptureService capture, string? saveCopyTo = null)
    {
        var window = capture.FindGameWindow();
        if (window is null || window.IsMinimized) return null;
        var frame = capture.Capture(window, new PixelRect(0, 0, window.ClientRect.Width, window.ClientRect.Height));
        if (frame is null) return null;

        using var bgr = CvImage.ToBgrMat(frame);
        double k = Math.Min(1.0, MaxSide / (double)Math.Max(bgr.Width, bgr.Height));
        using var scaled = new Mat();
        if (k < 1) Cv2.Resize(bgr, scaled, new Size((int)Math.Round(bgr.Width * k), (int)Math.Round(bgr.Height * k)), 0, 0, InterpolationFlags.Area);
        else bgr.CopyTo(scaled);
        Cv2.ImEncode(".jpg", scaled, out var jpeg, new ImageEncodingParam(ImwriteFlags.JpegQuality, 88));

        if (saveCopyTo is not null)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(saveCopyTo)!);
                File.WriteAllBytes(saveCopyTo, jpeg);
            }
            catch (IOException) { }
        }
        return jpeg;
    }
}
