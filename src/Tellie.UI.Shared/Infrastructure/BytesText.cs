using System.Globalization;

namespace Tellie.App.Infrastructure;

public static class BytesText
{
    public static string Format(long b) => b switch
    {
        < 1024 => b + " B",
        < 1024 * 1024 => (b / 1024.0).ToString("0.#", CultureInfo.CurrentCulture) + " KB",
        < 1024L * 1024 * 1024 => (b / 1048576.0).ToString("0.#", CultureInfo.CurrentCulture) + " MB",
        _ => (b / 1073741824.0).ToString("0.##", CultureInfo.CurrentCulture) + " GB",
    };
}
