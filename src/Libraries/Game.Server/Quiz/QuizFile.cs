using System.Text.Json;
using System.Text.Json.Serialization;
using Pallasite.API.Packets;

namespace Pallasite.Game.Quiz;

/// <summary>A question in both languages; <see cref="Yes"/>: the answer is O</summary>
internal sealed record QuizQuestion(string Pt, string En, bool? Yes);

/// <summary><c>quiz.json</c>, the operator's questions</summary>
internal sealed class QuizFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public IReadOnlyList<QuizQuestion> Questions { get; init; } = [];

    /// <summary>The file, checked; false and the mistake otherwise</summary>
    internal static bool TryParse(string text, out QuizFile file, out string error)
    {
        file = new QuizFile();
        try
        {
            file = JsonSerializer.Deserialize<QuizFile>(text, Options) ?? new QuizFile();
        }
        catch (JsonException e)
        {
            error = e.Message;
            return false;
        }

        error = "";
        if (file.Questions is not { Count: > 0 }) error = "there is no question";
        for (var i = 0; error.Length == 0 && i < file.Questions.Count; i++)
        {
            var q = file.Questions[i];
            if (q is null || !IsLine(q.Pt) || !IsLine(q.En)) error = $"question {i + 1}: pt and en are one line each, of 1 to {ChatOutcoming.MaxMessageLength} characters";
            else if (q.Yes is null) error = $"question {i + 1}: yes is missing (true: the answer is O)";
        }

        return error.Length == 0;
    }

    private static bool IsLine(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= ChatOutcoming.MaxMessageLength && !text.Any(char.IsControl);
}
