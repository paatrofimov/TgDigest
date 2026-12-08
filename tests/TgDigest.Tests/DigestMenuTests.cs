using FluentAssertions;
using TgDigest.Bot;

namespace TgDigest.Tests;

public class DigestMenuTests
{
    [Test]
    public void Every_button_parses_back_into_its_request()
    {
        var data = DigestMenu
            .Keyboard()
            .InlineKeyboard.SelectMany(row => row)
            .Select(b => b.CallbackData)
            .ToList();

        data.Select(DigestMenu.Parse)
            .Should()
            .BeEquivalentTo([
                new DigestRequest(null),
                new DigestRequest(1),
                new DigestRequest(3),
                new DigestRequest(7),
            ]);
        data.Should()
            .OnlyContain(d => d!.Length <= 64, "Telegram limits callback data to 64 bytes");
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("digest:2")]
    [TestCase("digest:abc")]
    [TestCase("other:1")]
    public void Unknown_data_is_ignored(string? data)
    {
        DigestMenu.Parse(data).Should().BeNull();
    }

    [Test]
    public void Unread_request_dispatches_unread_mode_to_the_bot()
    {
        WorkflowDispatcher
            .Inputs(new DigestRequest(null))
            .Should()
            .Contain("mode", "Unread")
            .And.Contain("delivery", "Bot")
            .And.Contain("send-empty", "true");
    }

    [Test]
    public void Period_request_dispatches_its_days()
    {
        WorkflowDispatcher
            .Inputs(new DigestRequest(7))
            .Should()
            .Contain("mode", "Period")
            .And.Contain("period-days", "7");
    }

    [Test]
    public void Read_button_data_round_trips()
    {
        var data = TgDigest.Telegram.BotSink.ReadButtonData(5);

        DigestMenu.ParseRead(data).Should().Be(new ReadRequest(5));
        DigestMenu.Parse(data).Should().BeNull();
    }

    [TestCase(null)]
    [TestCase("read:")]
    [TestCase("read:0")]
    [TestCase("read:-1")]
    [TestCase("read:abc")]
    [TestCase("digest:1")]
    public void Unknown_read_data_is_ignored(string? data)
    {
        DigestMenu.ParseRead(data).Should().BeNull();
    }

    [Test]
    public void Read_request_dispatches_marks_id()
    {
        WorkflowDispatcher
            .Inputs(new ReadRequest(42))
            .Should()
            .Equal(new Dictionary<string, string> { ["marks-id"] = "42" });
    }
}
