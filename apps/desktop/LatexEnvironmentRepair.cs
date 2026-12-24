using System.Text.RegularExpressions;

namespace PrismLocal;

internal static class LatexEnvironmentRepair
{
    static readonly Regex Mismatch = new(
        @"\\begin\{(?<open>[^{}]+)\} on input line (?<line>\d+) ended by \\end\{(?<close>[^{}]+)\}");
    static readonly Regex Command = new(
        @"(?m)(?<!\\)%[^\r\n]*|(?<!\\)\\(?:(?<kind>begin|end)\s*\{(?<name>[\w@*-]+)\}|(?<heading>chapter|(?:sub){0,2}section)\b)");

    static bool IsLiteral(string name) => name is "verbatim" or "verbatim*" or "lstlisting" or "minted" or "Verbatim";
    static bool IsList(string name) => name is "itemize" or "enumerate" or "description";

    public static string? Propose(string source, int line, string diagnostic)
    {
        var mismatch = Mismatch.Match(diagnostic);
        if (!mismatch.Success || !int.TryParse(mismatch.Groups["line"].Value, out var openLine)) return null;

        var opener = mismatch.Groups["open"].Value;
        var closer = mismatch.Groups["close"].Value;
        var target = DocumentSlices.Select(source, "línea " + line, 0);
        var openSlice = DocumentSlices.Select(source, "línea " + openLine, 0);
        var environments = new List<(string Name, int Offset)>();
        int? heading = null;
        foreach (Match command in Command.Matches(source))
        {
            if (command.Index >= target.Offset + target.Text.Length) break;
            var kind = command.Groups["kind"].Value;
            var name = command.Groups["name"].Value;
            var top = environments.LastOrDefault();
            if (IsLiteral(top.Name))
            {
                var lineStart = source.LastIndexOf('\n', command.Index) + 1;
                if (kind != "end" || name != top.Name || !string.IsNullOrWhiteSpace(source[lineStart..command.Index]))
                    continue;
            }
            if (command.Groups["heading"].Success && top.Name == opener && IsList(opener) &&
                top.Offset >= openSlice.Offset && top.Offset < openSlice.Offset + openSlice.Text.Length)
                heading ??= command.Index;

            if (kind == "begin")
            {
                environments.Add((name, command.Index));
                continue;
            }
            if (kind != "end") continue;
            if (name == top.Name)
            {
                environments.RemoveAt(environments.Count - 1);
                continue;
            }

            // The diagnostic identifies both the still-open environment and the unexpected closer.
            if (command.Index < target.Offset || name != closer || top.Name != opener ||
                top.Offset < openSlice.Offset || top.Offset >= openSlice.Offset + openSlice.Text.Length)
                return null;

            var close = @"\end{" + opener + "}";
            if (environments.Any(environment => environment.Name == closer))
            {
                var position = heading ?? command.Index;
                var newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
                return source.Insert(position, close + newline);
            }

            // An unmatched closer must not enclose the intervening text in a different environment.
            if (closer == "document") return null;
            var replacement = IsList(opener) && IsList(closer) && heading == null ? close : "";
            return source[..command.Index] + replacement + source[(command.Index + command.Length)..];
        }
        return null;
    }
}
