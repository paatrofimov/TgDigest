using FluentAssertions;

namespace TgDigest.Tests;

/// <summary>
/// Сервис только читает. Messages_GetHistory прочитанность не меняет; меняют ее (или видимые другим счетчики)
/// только явные вызовы ниже: прочитать историю, упоминания, реакции, ветку комментариев, засчитать просмотр
/// поста или истории, снять отметку «непрочитано», выставить статус «в сети».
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

    [Test]
    public void Sources_never_call_mark_as_read_methods()
    {
        var src = Path.Combine(FindRepoRoot(), "src");
        var offenders = Directory
            .EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f =>
                !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
            )
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, i, line)))
            .Where(x =>
                !x.line.TrimStart().StartsWith("//") && !x.line.TrimStart().StartsWith("///")
            )
            .Where(x =>
                Forbidden.Any(m => x.line.Contains(m + "(") || x.line.Contains(m + "Async("))
            )
            .Select(x => $"{Path.GetRelativePath(src, x.f)}:{x.i + 1}")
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
