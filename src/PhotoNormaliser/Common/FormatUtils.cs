using System.Globalization;

namespace PhotoNormaliser.Common;

public static class FormatUtils
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB" };

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        double size = bytes;
        int unitIndex = 0;
        while (size >= 1024 && unitIndex < Units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        string format = unitIndex == 0 ? "0" : "0.##";
        return size.ToString(format, CultureInfo.InvariantCulture) + " " + Units[unitIndex];
    }
}
