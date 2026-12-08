using FluentAssertions;

namespace TgDigest.Tests;

/// <summary>
/// Сервис только читает. Messages_GetHistory прочитанность не меняет; меняют ее (или видимые другим счетчики)
/// только явные вызовы ниже: прочитать историю, упоминания, реакции, ветку комментариев, засчитать просмотр
/// поста или истории, снять отметку «непрочитано», выставить статус «в сети».
/// Исключение – ReadMarker (роль markread, кнопка «Прочитать всё из сводки»): ему можно только ReadHistory
/// и MarkDialogUnread, остальное запрещено и там.
/// </summary>
public class ReadOnlyGuardTests
{
    private static readonly string[] Forbidden =
    [
        "ReadHistory",
        "ReadSavedHistory",
        "ReadDiscussion",
        "ReadMentions",
        "ReadReactions",
        "ReadMessageContents",
        "ReadStories",
        "IncrementStoryViews",
        "GetMessagesViews",
        "MarkDialogUnread",
        "UpdateStatus",
    ];

    private static readonly string ReadMarkerFile = Path.Combine(
        "TgDigest.Telegram",
        "ReadMarker.cs"
    );
    private static readonly string[] AllowedInReadMarker = ["ReadHistory", "MarkDialogUnread"];

    [Test]
    public void Sources_never_call_mark_as_read_methods()
    {
        var src = Path.Combine(FindRepoRoot(), "src");
        File.Exists(Path.Combine(src, ReadMarkerFile)).Should().BeTrue();
        var offenders = Directory
            .EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f =>
                !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
            )
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, i, line)))
            .Where(x =>
                !x.line.TrimStart().StartsWith("//") && !x.line.TrimStart().StartsWith("///")
            )
            .Select(x => (x.i, x.line, rel: Path.GetRelativePath(src, x.f)))
            .Where(x =>
                Forbidden
                    .Where(m => x.rel != ReadMarkerFile || !AllowedInReadMarker.Contains(m))
                    .Any(m => x.line.Contains(m + "(") || x.line.Contains(m + "Async("))
            )
            .Select(x => $"{x.rel}:{x.i + 1}")
            .ToList();

        offenders.Should().BeEmpty();
    }

    public static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TgDigest.sln")))
            dir = dir.Parent;
        return dir?.FullName
            ?? throw new InvalidOperationException("Не найден корень репо (TgDigest.sln).");
    }
}
