using Martlet.Conversation;
using Martlet.Core.Settings;
using Martlet.Providers;

namespace Martlet.Conversation.Tests;

public sealed class WeakModelHandlingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 20, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("ok")]
    [InlineData("Thanks!")]
    [InlineData("haha")]
    [InlineData("Got it.")]
    [InlineData("hey")]
    public void Director_skips_trivial_turns_in_0ms(string words)
    {
        Assert.True(Director.IsTrivialTurn(words));
    }

    [Theory]
    [InlineData("ok?")]
    [InlineData("Set a reminder for 5pm")]
    [InlineData("What do you remember about my cat?")]
    [InlineData("Thanks, can you look up Elden Ring?")]
    public void Director_keeps_real_requests_and_questions(string words)
    {
        Assert.False(Director.IsTrivialTurn(words));
    }

    [Fact]
    public void Director_triage_narrows_tool_sets_or_returns_empty_on_none()
    {
        var director = CheckIns.BuiltIn.First(c => c.Id == CheckIns.Director);
        var offered = CheckIns.DirectorSets;
        var job = Director.TriageJob("Remind me to stretch in 10 minutes", offered, director);
        Assert.NotNull(job);
        Assert.Equal(128, job.MaxOutputTokens);
        Assert.False(job.Reasoning);

        var none = Director.ParseTriage("<think>just chatting</think>\nNONE", offered);
        Assert.NotNull(none);
        Assert.Empty(none);

        var narrowed = Director.ParseTriage("reminders", offered);
        Assert.NotNull(narrowed);
        Assert.Contains(CheckInToolSets.RemindersId, narrowed);
        Assert.Contains(CheckInToolSets.NextReplyId, narrowed);
        Assert.Contains(SkillTools.SetId, narrowed);
        Assert.True(narrowed.Count < offered.Count);

        Assert.Null(Director.ParseTriage("not sure what to pick", offered));
    }

    [Fact]
    public void Callbacks_support_delta_add_and_drop_without_rewriting_existing_items()
    {
        var keeper = CheckIns.BuiltIn.First(c => c.Id == CheckIns.Callbacks);
        var state = new CheckInState
        {
            Now = Now,
            Callbacks =
            [
                new(Now.AddMinutes(-30), "open - stuck on the final boss"),
                new(Now.AddMinutes(-15), "joke - owns the fridge")
            ]
        };

        var verdict = CheckInAnswers.Read(keeper, "DROP 1\nADD: quote - \"one more try\"", state);
        Assert.True(verdict.Readable);
        Assert.True(verdict.Act);
        Assert.Equal(["joke - owns the fridge", "quote - \"one more try\""], verdict.Tags);
    }

    [Fact]
    public void Tool_argument_parser_repairs_weak_model_json_and_self_corrected_calls_stay_green()
    {
        var call = new TextToolCall("c1", "remind_next_reply", "```json\n{\"text\": \"Line one\nLine two\",}\n```");
        Assert.Equal("Line one\nLine two", CheckInToolSets.Argument(call, "text"));

        var uses = new List<CheckInToolUse>
        {
            new("reminders", "reminders", "Missing action.", true),
            new("reminders", "reminders", "Reminder set.", false)
        };
        Assert.Null(CheckInToolHost.FirstBroken(uses));

        var stillBroken = new List<CheckInToolUse>
        {
            new("reminders", "reminders", "Missing action.", true),
            new("memory", "memory_find", "Found 1.", false)
        };
        Assert.Equal("reminders", CheckInToolHost.FirstBroken(stillBroken)?.Tool);
    }

    [Fact]
    public void PromptTextGuard_cuts_leaked_martlet_tags_and_raw_tool_json()
    {
        Assert.Equal("Sure! ", PromptTextGuard.Before("Sure! [MARTLET_DIRECTIVES]\nFollow this."));
        Assert.Equal("Okay. ", PromptTextGuard.Before("Okay. <tool_call>{\"name\":\"reminders\"}"));
        Assert.Equal("Let me check.\n", PromptTextGuard.Before("Let me check.\n{\"name\":\"reminders\",\"arguments\":{}}"));
    }

    [Fact]
    public void ContextBoard_separates_passive_notes_from_urgent_directives()
    {
        var board = new ContextBoard();
        board.Post(ContextBoard.Screen, "Playing Elden Ring.", Now, TimeSpan.FromMinutes(5));
        board.Post("check-in-director", "Tell the user the reminder is set.", Now, TimeSpan.FromMinutes(5), consume: true);
        var snap = board.Snapshot(Now);
        Assert.Equal("Playing Elden Ring.", snap.PassiveText);
        Assert.Equal("Tell the user the reminder is set.", snap.DirectiveText);
        var block = ContextBoard.FormatDirectives(snap.DirectiveText, "No spoilers.");
        Assert.Equal("[MARTLET_DIRECTIVES]\nTell the user the reminder is set.\nNo spoilers.\n[/MARTLET_DIRECTIVES]", block);
    }

    [Fact]
    public async Task ThinkingJobBoard_retries_once_with_larger_budget_on_reasoning_exhaustion()
    {
        var places = new BackgroundPlaces();
        var member = new BackgroundPlace("m1", "FastModel", 1) { Can = ThinkingCapability.Text };
        var seenBudgets = new List<int>();
        var board = new ThinkingJobBoard(places, () => [member], (_, job, _) =>
        {
            seenBudgets.Add(job.MaxOutputTokens);
            return Task.FromResult(seenBudgets.Count == 1
                ? ThinkingAnswer.ReasoningLimit("spent 600 tokens on thinking")
                : ThinkingAnswer.Done("OK"));
        });

        var result = await board.RunAsync(new ThinkingJob
        {
            Kind = ThinkingJobKind.CheckIn,
            Instructions = "Check.",
            Text = "Check now.",
            MaxOutputTokens = 600,
            Reasoning = false
        }, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("OK", result.Text);
        Assert.Equal(2, seenBudgets.Count);
        Assert.Equal(600, seenBudgets[0]);
        Assert.True(seenBudgets[1] >= 2_048);
    }

    [Fact]
    public async Task ThinkingJobBoard_deprioritizes_unreliable_member_for_that_job_kind_only()
    {
        var places = new BackgroundPlaces();
        var flaky = new BackgroundPlace("a-flaky", "Flaky", 1) { Can = ThinkingCapability.Text, Rank = 0 };
        var steady = new BackgroundPlace("b-steady", "Steady", 1) { Can = ThinkingCapability.Text, Rank = 1 };
        var board = new ThinkingJobBoard(places, () => [flaky, steady], (member, job, _) =>
        {
            if (member.Id == "a-flaky" && job.Kind == ThinkingJobKind.Director)
                return Task.FromResult(ThinkingAnswer.Failed("bad tool call"));
            return Task.FromResult(ThinkingAnswer.Done("OK"));
        });

        // Three Director failures on flaky deprioritize it for Director, while steady picks up the work.
        for (var i = 0; i < 3; i++)
        {
            var r = await board.RunAsync(new ThinkingJob
            {
                Kind = ThinkingJobKind.Director,
                Instructions = "Act.",
                Text = $"Turn {i}",
                MaxOutputTokens = 600
            }, CancellationToken.None);
            Assert.True(r.Succeeded);
            Assert.Equal("b-steady", r.MemberId);
        }

        Assert.True(board.IsDeprioritized("a-flaky", ThinkingJobKind.Director));
        Assert.False(board.IsDeprioritized("a-flaky", ThinkingJobKind.Digest));
        Assert.Equal("b-steady", board.Find(ThinkingJobKind.Director)?.Id);
        Assert.Equal("a-flaky", board.Find(ThinkingJobKind.Digest)?.Id);
        Assert.Contains(board.Status().Reliability, r => r.MemberId == "a-flaky" && r.Kind == "director" && r.Deprioritized);
    }
}
