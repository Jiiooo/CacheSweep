using System.Globalization;
using System.Text.RegularExpressions;
using CacheSweep.Core.Platform;

namespace CacheSweep.Core.Ai;

/// <summary>Everything the model is told about a folder: names and a size, never file contents.</summary>
public sealed record FolderQuestion(string Path, IReadOnlyList<string> Children, long Bytes, string Language);

/// <summary>Builds a question without personal names in it, and words it for the model.</summary>
public static partial class FolderPrompt
{
    private const int MaxChildren = 12;
    private const int MaxNameLength = 60;
    private const int MaxPathLength = 200;
    private const string UserName = "%USERNAME%";
    private const string Profile = "%USERPROFILE%";

    [GeneratedRegex(@"^[a-z]:\\Users\\(?!(?:Public|Default|All Users)(?:\\|$))([^\\]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ProfileFolder();

    /// <param name="userName">The signed-in user, removed wherever it shows up as a word.</param>
    public static FolderQuestion Ask(
        string folder, IEnumerable<string> children, long bytes, string language, string userName, string userProfile)
    {
        var profile = userProfile.TrimEnd('\\');
        var names = new List<string> { userName, System.IO.Path.GetFileName(profile) };

        var path = folder;
        if (profile.Length > 0 && (path.Equals(profile, StringComparison.OrdinalIgnoreCase)
                                   || path.StartsWith(profile + "\\", StringComparison.OrdinalIgnoreCase)))
            path = Profile + path[profile.Length..];

        // Another account's profile folder, or this one on a second drive.
        var other = ProfileFolder().Match(path);
        if (other.Success)
        {
            names.Add(other.Groups[1].Value);
            path = Profile + path[other.Length..];
        }

        string Clean(string text, int length)
        {
            // The variable is ours, so only the text around it is searched for names.
            var parts = text.Split(Profile);
            for (var i = 0; i < parts.Length; i++)
            {
                foreach (var name in names.Where(n => n.Length > 1).OrderByDescending(n => n.Length))
                    parts[i] = Regex.Replace(parts[i], $@"(?<!\p{{L}}){Regex.Escape(name)}(?!\p{{L}})", UserName,
                        RegexOptions.IgnoreCase);
            }

            var cleaned = new string(string.Join(Profile, parts)
                .Where(c => !char.IsControl(c) && c is not ('<' or '>' or '|')).ToArray());
            return cleaned.Length <= length ? cleaned : cleaned[..length];
        }

        return new FolderQuestion(
            Clean(path, MaxPathLength),
            children.Take(MaxChildren).Select(name => Clean(name, MaxNameLength)).ToList(),
            bytes,
            language);
    }

    /// <summary>
    /// The ChatML prompt for Qwen3, with its thinking step already closed. The whole prompt is written in
    /// the answer's language, because a small model otherwise drifts back to English.
    /// </summary>
    public static string ToChatMl(FolderQuestion question)
    {
        var indonesian = question.Language == AppLanguage.Indonesian;
        var system = indonesian
            ? "Kamu menjelaskan folder Windows kepada pengguna biasa. Selalu jawab dalam Bahasa Indonesia, "
              + "paling banyak dua kalimat pendek, tanpa mengulang pertanyaan. Kalau tidak yakin, katakan begitu. "
              + "Jangan pernah menyuruh pengguna menghapus apa pun."
            : "You explain Windows folders to ordinary users. Answer in English, in at most two short sentences, "
              + "without repeating the question. If you are not sure, say so. Never tell the user to delete anything.";

        var size = SizeFormatter.Format(question.Bytes, CultureInfo.InvariantCulture);
        var children = question.Children.Count == 0 ? "-" : string.Join(", ", question.Children);
        var user = indonesian
            ? $"Folder: {question.Path}\nUkuran: {size}\nSubfolder terbesar: {children}\n"
              + "Folder ini kemungkinan milik aplikasi atau komponen Windows apa, dan apa isinya?"
            : $"Folder: {question.Path}\nSize: {size}\nLargest subfolders: {children}\n"
              + "Which application or Windows component does this folder probably belong to, and what does it hold?";

        return $"<|im_start|>system\n{system}<|im_end|>\n<|im_start|>user\n{user}<|im_end|>\n"
               + "<|im_start|>assistant\n<think>\n\n</think>\n\n";
    }
}
