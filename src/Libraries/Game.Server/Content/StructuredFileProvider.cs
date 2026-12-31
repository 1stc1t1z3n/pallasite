using Microsoft.Extensions.FileProviders;
using Pallasite.Game.Types;

namespace Pallasite.Game;

public class StructuredFileProvider : IStructuredFileProvider
{
    private readonly IFileProvider _fileProvider;
    private static readonly char[] Separator = [' ', '\t'];

    public StructuredFileProvider(IFileProvider fileProvider)
    {
        _fileProvider = fileProvider;
    }

    public async Task<StructuredFile> GetAsync(string path)
    {
        var file = _fileProvider.GetFileInfo(path);
        if (!file.Exists) throw new FileNotFoundException("Structured file not found", path);

        await using var fs = file.CreateReadStream();
        using var reader = new StreamReader(fs);
        var values = new Dictionary<string, string>();
        while (await reader.ReadLineAsync() is { } line)
        {
            line = line.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;

            // the key ends at its first space or tab, and the values are split on any run of both: a key followed by a
            // tab once lost its first value (the value started at the first space, after that number)
            var i = line.IndexOfAny(Separator);
            if (i < 0) continue;

            var keyword = line[..i];
            values[keyword] = string.Join(' ', line[i..].Split(Separator, StringSplitOptions.RemoveEmptyEntries));
        }

        return new StructuredFile(values);
    }
}