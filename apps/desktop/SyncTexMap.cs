using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace PrismLocal;

internal sealed class SyncTexMap
{
    const double ScaledPointsPerPdfPoint = 65536d * 72.27 / 72;
    static readonly Regex BoxPattern = new(
        @"^[\(h](\d+),(\d+)(?:,\d+)?:([-\d]+),([-\d]+):([-\d]+),([-\d]+),([-\d]+)$", RegexOptions.Compiled);

    readonly record struct Box(string File, int Line, double Left, double Right, double Top, double Bottom, double Baseline);
    readonly Dictionary<int, List<Box>> pages = [];

    public static void Store(string source, string destination, string buildRoot, string sidecar)
    {
        var sync = Path.ChangeExtension(source, ".synctex.gz");
        if (!File.Exists(sync))
        {
            File.Delete(sidecar);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(sidecar)!);
        var temporary = sidecar + "." + Guid.NewGuid() + ".tmp";
        try
        {
            using (var output = new GZipStream(File.Create(temporary), CompressionLevel.Fastest))
            {
                var pdf = new FileInfo(destination);
                var header = $"{pdf.Length.ToString(CultureInfo.InvariantCulture)}\n{pdf.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)}\n{buildRoot}\n";
                output.Write(Encoding.UTF8.GetBytes(header));
                using var input = new GZipStream(File.OpenRead(sync), CompressionMode.Decompress);
                input.CopyTo(output);
            }
            File.Move(temporary, sidecar, true);
        }
        finally { File.Delete(temporary); }
    }

    public static SyncTexMap? Read(string pdfPath, string sidecar)
    {
        if (!File.Exists(sidecar)) return null;
        using var reader = new StreamReader(new GZipStream(File.OpenRead(sidecar), CompressionMode.Decompress));
        var pdf = new FileInfo(pdfPath);
        if (!long.TryParse(reader.ReadLine(), out var length) || length != pdf.Length ||
            !long.TryParse(reader.ReadLine(), out var modified) || modified != pdf.LastWriteTimeUtc.Ticks) return null;
        var root = reader.ReadLine();
        if (root == null || !Path.IsPathFullyQualified(root) || reader.ReadLine() != "SyncTeX Version:1") return null;

        var map = new SyncTexMap();
        var files = new Dictionary<int, string>();
        double unit = 1, magnification = 1000, xOffset = 0, yOffset = 0;
        int page = 0;
        while (reader.ReadLine() is { } record)
        {
            if (record.StartsWith("Input:", StringComparison.Ordinal))
            {
                var fields = record.Split(':', 3);
                if (fields.Length != 3 || !int.TryParse(fields[1], out var tag) ||
                    !fields[2].EndsWith(".tex", StringComparison.OrdinalIgnoreCase)) continue;
                var fullPath = Path.GetFullPath(fields[2], root);
                var relative = Path.GetRelativePath(root, fullPath);
                if (relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                    !Path.IsPathRooted(relative))
                    files[tag] = relative;
                continue;
            }
            if (record.Length == 0) continue;
            if (record[0] == '{')
            {
                int.TryParse(record.AsSpan(1), out page);
                continue;
            }
            if (record[0] == '}') { page = 0; continue; }
            if (page == 0)
            {
                var header = record.Split(':', 2);
                if (header.Length != 2 || !double.TryParse(header[1], CultureInfo.InvariantCulture, out var value)) continue;
                switch (header[0])
                {
                    case "Unit": unit = value; break;
                    case "Magnification": magnification = value; break;
                    case "X Offset": xOffset = value; break;
                    case "Y Offset": yOffset = value; break;
                }
                continue;
            }
            if (record[0] is not ('(' or 'h')) continue;
            var box = BoxPattern.Match(record);
            if (!box.Success || !int.TryParse(box.Groups[1].ValueSpan, out int fileId) ||
                !files.TryGetValue(fileId, out var relativePath) || !int.TryParse(box.Groups[2].ValueSpan, out var line) || line < 1)
                continue;

            var scale = unit * magnification / (1000 * ScaledPointsPerPdfPoint);
            double Coordinate(int group) => double.Parse(box.Groups[group].ValueSpan, CultureInfo.InvariantCulture) * scale;
            var x = Coordinate(3) + xOffset * unit / ScaledPointsPerPdfPoint;
            var y = Coordinate(4) + yOffset * unit / ScaledPointsPerPdfPoint;
            var width = Coordinate(5);
            var height = Coordinate(6);
            var depth = Coordinate(7);
            if (width <= 0 || height + depth > 65) continue;
            if (!map.pages.TryGetValue(page, out var boxes)) map.pages[page] = boxes = [];
            boxes.Add(new Box(relativePath, line, x, x + width, y - Math.Max(height, 4), y + Math.Max(depth, 1), y));
        }
        return map.pages.Count > 0 ? map : null;
    }

    public (string File, int Line)? Find(int page, double x, double y)
    {
        if (!pages.TryGetValue(page, out var boxes)) return null;
        Box? best = null;
        var bestScore = double.PositiveInfinity;
        foreach (var box in boxes)
        {
            var vertical = Math.Max(0, Math.Max(box.Top - y, y - box.Bottom));
            var horizontal = Math.Max(0, Math.Max(box.Left - x, x - box.Right));
            if (vertical > 24 || horizontal > 60) continue;
            var score = 4 * vertical + horizontal + Math.Abs(box.Baseline - y) * 0.18 + (box.Right - box.Left) * 0.001;
            if (score >= bestScore) continue;
            bestScore = score;
            best = box;
        }
        return best is { } location ? (location.File, location.Line) : null;
    }
}
