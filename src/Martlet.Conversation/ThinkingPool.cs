using Martlet.Core.Contracts;
using Martlet.Core.Settings;
using Martlet.Providers;

namespace Martlet.Conversation;

/// <summary>What a job needs from a member, and what a member can do: text, pictures (vision), recordings (audio) and tool calls
/// (tools: only members on an OpenAI-compatible endpoint, which does function calling; a paired computer's gateway doesn't).</summary>
[Flags]
public enum ThinkingCapability { None = 0, Text = 1, Vision = 2, Audio = 4, Tools = 8 }

/// <summary>How a job asks the board for a slot: its kind, its priority (highest first) and whether it must leave the pool's
/// last free slot for fast kinds (<see cref="KeepLastFree"/>). <see cref="Pool"/> is the whole pool the last-slot rule counts
/// (null: the places it may run on).</summary>
public sealed record ThinkingDemand(ThinkingJobKind Kind, int Priority, bool KeepLastFree, IReadOnlyList<BackgroundPlace>? Pool = null)
{
    /// <summary>When no slot is free, the broker stops a running preemptible Thinking pool job of lower priority on a place of
    /// this demand's pool to make space (<see cref="ThinkingPoolPolicy.PreemptLowerPriority"/>).</summary>
    public bool PreemptsLower { get; init; }
    /// <summary>Waits at the front of the line for its priority (a job that was stopped for higher-priority work).</summary>
    public bool Front { get; init; }
    /// <summary>Takes the smartest free place first (<see cref="BackgroundPlace.Smarts"/>; Runs on: Prefer smart).</summary>
    public bool SmartFirst { get; init; }

    public static ThinkingDemand For(ThinkingJobKind kind, IReadOnlyList<BackgroundPlace>? pool = null, ThinkingPriority? priority = null) =>
        new(kind, (int)(priority ?? ThinkingJobKinds.Priority(kind)), !ThinkingJobKinds.IsFast(kind), pool);
}

/// <summary>How the Thinking pool's line treats priority and failures (Companion › Background thinking, from
/// <see cref="ThinkingPoolSettings"/>). <see cref="PreemptLowerPriority"/>: a job that finds no free slot stops a running job of
/// lower priority; the stopped job keeps its priority and waits at the front of the line for it. After every
/// <see cref="RaiseAfterStops"/> such stops, the stopped job's priority goes up by one. <see cref="Retries"/>: how many more
/// times a job that failed or timed out on every member it could use is tried again, at the priority it had then.</summary>
public sealed record ThinkingPoolPolicy(bool PreemptLowerPriority = true, int RaiseAfterStops = ThinkingPoolSettings.DefaultRaiseAfterStops,
    int Retries = ThinkingPoolSettings.DefaultRetries)
{
    public static ThinkingPoolPolicy Default { get; } = new();
    /// <summary>The line as before these rules: no stops for priority and no retries. A board uses it until its owner sets
    /// <see cref="ThinkingJobBoard.Policy"/> (the desktop sets it from the settings).</summary>
    public static ThinkingPoolPolicy Off { get; } = new(false, ThinkingPoolSettings.DefaultRaiseAfterStops, 0);

    public static ThinkingPoolPolicy From(ThinkingPoolSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new(settings.PreemptLowerPriority,
            Math.Clamp(settings.RaisePriorityAfterStops, ThinkingPoolSettings.MinRaiseAfterStops, ThinkingPoolSettings.MaxRaiseAfterStops),
            Math.Clamp(settings.RetriesOnFailure, 0, ThinkingPoolSettings.MaxRetries));
    }
}

/// <summary>One job for the Thinking pool: instructions (the system text), the text to work on and optionally one picture and
/// one recording. <see cref="Timeout"/> bounds the run once a member took it; with <see cref="DropWhenStale"/> it bounds the
/// wait as well, and a job that no member took in time is dropped (<see cref="ThinkingJobOutcome.Stale"/>). The text is
/// private: it never goes to logs or status files.</summary>
public sealed record ThinkingJob
{
    public required ThinkingJobKind Kind { get; init; }
    public required string Instructions { get; init; }
    public required string Text { get; init; }
    public BoundedImage? Image { get; init; }
    public BoundedWaveAudio? Audio { get; init; }
    /// <summary>Null: the kind's priority.</summary>
    public ThinkingPriority? Priority { get; init; }
    /// <summary>Null: text, plus vision with an image and audio with a recording.</summary>
    public ThinkingCapability? Needs { get; init; }
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>When a member's provider limited the job's requests, how long after the job started it stops waiting for a
    /// member and ends (Stale) instead of waiting in line for its whole <see cref="Timeout"/>; null waits the whole timeout. An
    /// attempt that already runs is never cut. The director uses it, so the user hears soon that the work didn't start (#1152).</summary>
    public TimeSpan? GiveUpWhenLimitedAfter { get; init; }
    public bool DropWhenStale { get; init; }
    public int MaxOutputTokens { get; init; } = 1_024;
    /// <summary>Whether the member thinks step by step first: true on (slower), false off (judges), null the model's default.</summary>
    public bool? Reasoning { get; init; }
    /// <summary>The tools the member's model may call (a check-in's tool sets); only members that can call tools take the job.</summary>
    public IReadOnlyList<TextToolDefinition> Tools { get; init; } = [];
    /// <summary>Runs the calls the model makes; required with <see cref="Tools"/>. It lives as long as the job, over every member
    /// the board tries.</summary>
    public IConversationToolHost? ToolHost { get; init; }
    /// <summary>How many tool rounds one attempt may use before the model must answer in text.</summary>
    public int MaxToolRounds { get; init; }
    /// <summary>A few words that say what the job is for, for the Thinking requests page and its status file (never private
    /// text: no words from the conversation; cut to 200 characters there). Null: the kind's own name.</summary>
    public string? Label { get; init; }
    /// <summary>The companion the job is for (its name); null: the one the board's requests name (<see cref="ThinkingRequests.Origin"/>).</summary>
    public string? Origin { get; init; }
    /// <summary>Where it runs (a check-in's own Runs on); null: the kind's (<see cref="ThinkingJobBoard.RunsOn"/>).</summary>
    public ThinkingRunsOn? RunsOn { get; init; }

    public ThinkingCapability Required => (Needs ?? ThinkingCapability.Text |
        (Image is null ? ThinkingCapability.None : ThinkingCapability.Vision) |
        (Audio is null ? ThinkingCapability.None : ThinkingCapability.Audio)) |
        (Tools.Count > 0 ? ThinkingCapability.Tools : ThinkingCapability.None);

    public void Validate()
    {
        ContractRules.Defined(Kind);
        ContractRules.Require(!string.IsNullOrWhiteSpace(Text) && Instructions is not null, "A Thinking pool job needs text.");
        ContractRules.Require(Timeout > TimeSpan.Zero && Timeout <= TimeSpan.FromHours(1), "A Thinking pool job's timeout is up to an hour.");
        ContractRules.Require(MaxOutputTokens is >= 1 and <= 65_536, "A Thinking pool job writes 1-65536 tokens.");
        ContractRules.Require(Tools is not null && (Tools.Count == 0 || ToolHost is not null) &&
            MaxToolRounds is >= 0 and <= BoundedTextInput.HardMaxToolRounds, $"A Thinking pool job with tools needs a tool host and 0-{BoundedTextInput.HardMaxToolRounds} rounds.");
        RunsOn?.Validate();
    }

    public override string ToString() => $"{nameof(ThinkingJob)} {ThinkingJobKinds.Name(Kind)} (content omitted)";
}

/// <summary>How a pool job ended. <see cref="Preempted"/>: the live conversation needed its member, and the job's result was
/// dropped (a summary is only worth its moment); other kinds wait in line again instead.</summary>
public enum ThinkingJobOutcome { Succeeded, NoMember, Stale, Failed, TimedOut, Preempted }

/// <summary>A member's answer to one attempt: its text, or that it was busy, unavailable or failed (try the next member).
/// <see cref="HeldForLive"/>: the member's computer keeps its graphics card for a live conversation turn (its own or another
/// companion PC's), so the job waits and tries again; it is not a failure of the member. <see cref="Refused"/>: the member's
/// computer refused the request itself as invalid (a paired computer's gateway answered request.invalid), so it would refuse the
/// same kind of job again: the board passes it over for such jobs for a while (<see cref="ThinkingJobBoard.RefusedRest"/>).
/// <see cref="RateLimited"/>: the member's provider limited the request (busy now, such as HTTP 429), so the member cools down
/// (<see cref="ThinkingPoolLimits"/>, for <see cref="RetryAfter"/> when the provider said how long) and the job waits in line
/// for it or another member; it is not a failure of the job.</summary>
public sealed record ThinkingAnswer(string? Text, string? Problem = null, bool Cut = false)
{
    public bool HeldForLive { get; init; }
    public bool Refused { get; init; }
    public bool RateLimited { get; init; }
    /// <summary>The member spent its entire <see cref="ThinkingJob.MaxOutputTokens"/> budget on hidden thinking without
    /// producing any visible answer text (for example, a reasoning model that ignored <c>Reasoning = false</c>).</summary>
    public bool ReasoningExhausted { get; init; }
    /// <summary>How long the provider asked Martlet to wait (its Retry-After), when <see cref="RateLimited"/> and it said so.</summary>
    public TimeSpan? RetryAfter { get; init; }
    public static ThinkingAnswer Done(string text, bool cut = false) => new(text, null, cut);
    public static ThinkingAnswer Failed(string problem) => new(null, problem);
    public static ThinkingAnswer ReasoningLimit(string problem) => new(null, problem) { ReasoningExhausted = true };
    public static ThinkingAnswer Held(string problem) => new(null, problem) { HeldForLive = true };
    public static ThinkingAnswer Rejected(string problem) => new(null, problem) { Refused = true };
    public static ThinkingAnswer Limited(string problem, TimeSpan? retryAfter = null) =>
        new(null, problem) { RateLimited = true, RetryAfter = retryAfter };
    public override string ToString() => $"{nameof(ThinkingAnswer)} (problem: {Problem is not null})";
}

/// <summary>What a pool job produced: the answer <see cref="Text"/> on success, else the <see cref="Problem"/> in a few plain
/// words, plus the member that ran it (its place ID and computer name) and how many members it tried.</summary>
public sealed record ThinkingJobResult(ThinkingJobOutcome Outcome, string? Text, string? MemberId, string? Member, string? Problem,
    int Attempts, bool Cut = false)
{
    public bool Succeeded => Outcome == ThinkingJobOutcome.Succeeded;
    /// <summary>The model the member ran it with, when known.</summary>
    public string? Model { get; init; }
    /// <summary>How many times the live conversation stopped it (or a member held its graphics card for one) before it ended.</summary>
    public int Preemptions { get; init; }
    /// <summary>How many times higher-priority work stopped it (part of <see cref="Preemptions"/>).</summary>
    public int PriorityStops { get; init; }
    /// <summary>How many times it was tried again after it failed or timed out (<see cref="ThinkingPoolPolicy.Retries"/>).</summary>
    public int Retries { get; init; }
    /// <summary>The priority it had when it ended: its first priority, plus one for each raise after stops.</summary>
    public int Priority { get; init; }
    /// <summary>Where it was allowed to run (<see cref="ThinkingRunsOn.Name"/>: any, prefer-smart, smart-only, members).</summary>
    public string? RunsOn { get; init; }
    /// <summary>Why it went to its member (or to none), in a few plain words: "Prefer smart: no Smart member came free within
    /// 30 s, so a Standard one".</summary>
    public string? Placed { get; init; }
    public static ThinkingJobResult NoMember(ThinkingCapability needs) =>
        new(ThinkingJobOutcome.NoMember, null, null, null, $"the Thinking pool has no member that can do {Describe(needs)}", 0);

    /// <summary>Every member that could do the job is on a computer that doesn't answer now: callers use their fallback, as for
    /// <see cref="NoMember"/>.</summary>
    public static ThinkingJobResult Offline(ThinkingCapability needs) =>
        new(ThinkingJobOutcome.NoMember, null, null, null, $"every Thinking pool member that can do {Describe(needs)} is offline", 0);

    /// <summary>Every member that could do the job is external and the owner didn't let it receive pictures and recordings
    /// (<see cref="BackgroundPlace.Media"/>): callers use their fallback, as for <see cref="NoMember"/>.</summary>
    public static ThinkingJobResult NoConsent(ThinkingCapability needs, IReadOnlyList<BackgroundPlace> members) =>
        new(ThinkingJobOutcome.NoMember, null, null, null,
            $"{ThinkingPoolMedia.Names(members.Select(m => m.Name))} may not receive pictures and recordings, and no other member can do " +
            $"{Describe(needs)}. Tick May receive pictures and recordings on Companion › Background thinking to allow it", 0);

    public static string Describe(ThinkingCapability needs) => string.Join(" and ", new[]
    {
        needs.HasFlag(ThinkingCapability.Text) ? "text" : null,
        needs.HasFlag(ThinkingCapability.Vision) ? "pictures" : null,
        needs.HasFlag(ThinkingCapability.Audio) ? "recordings" : null,
        needs.HasFlag(ThinkingCapability.Tools) ? "tool calls" : null
    }.Where(word => word is not null));

    public override string ToString() => $"{nameof(ThinkingJobResult)} {Outcome} on {Member ?? "none"}";
}

/// <summary>One member in <see cref="ThinkingPoolStatus"/>: its place, slots in use and what it can do. <see cref="Online"/>:
/// whether its computer answers now (<see cref="BackgroundPlaces.Reachable"/>); an offline member's slots aren't in the pool's.</summary>
public sealed record ThinkingPoolMemberStatus(string Id, string Name, int Slots, int Used, ThinkingCapability Can, int Rank)
{
    public bool Online { get; init; } = true;
    /// <summary>Whether it may receive pictures and recordings (<see cref="BackgroundPlace.Media"/>).</summary>
    public bool Media { get; init; } = true;
    /// <summary>How many jobs it may start at once now (<see cref="ThinkingPoolLimits"/>): 0 while its provider asks Martlet to
    /// wait (until <see cref="CoolsUntil"/>), fewer than <see cref="Slots"/> for a while after it limited requests.</summary>
    public int SlotsNow { get; init; }
    public DateTimeOffset? CoolsUntil { get; init; }
    /// <summary>How smart its model is (<see cref="BackgroundPlace.Smarts"/>).</summary>
    public ThinkingSmarts Smarts { get; init; } = ThinkingSmarts.Standard;
}

/// <summary>Pictures and recordings in Thinking pool jobs: an external member gets them only when the owner allows it.</summary>
public static class ThinkingPoolMedia
{
    /// <summary>What a job with a picture or a recording needs.</summary>
    public const ThinkingCapability Needs = ThinkingCapability.Vision | ThinkingCapability.Audio;

    internal static string Names(IEnumerable<string> names)
    {
        var distinct = names.Distinct(StringComparer.Ordinal).ToArray();
        return distinct.Length <= 1 ? distinct.FirstOrDefault() ?? "" : $"{string.Join(", ", distinct[..^1])} and {distinct[^1]}";
    }
}

/// <summary>Where one job went and why (thinking-pool-status.json's recent placements; never the job's text): its kind, its Runs
/// on, the member (null: none) with its smarts level, how it ended and why it went there.</summary>
public sealed record ThinkingPoolPlacement(DateTimeOffset At, string Kind, string RunsOn, string? MemberId, string? Member, ThinkingSmarts? Smarts,
    string Outcome, string Why);

/// <summary>The rules of a job's Runs on (<see cref="ThinkingRunsOn"/>) on the board's members. They are one step of their own,
/// after what the member takes and can do: Smart only and These members keep members out; Prefer smart only orders them.</summary>
public static class ThinkingRunsOnRules
{
    /// <summary>The longest a Prefer smart job waits for one of the smartest members before a less smart one may take it.</summary>
    public static TimeSpan MaxPreferWait { get; } = TimeSpan.FromSeconds(30);

    /// <summary>How long a Prefer smart job with <paramref name="timeout"/> waits for one of the smartest members: a quarter of its
    /// timeout, at most <see cref="MaxPreferWait"/>.</summary>
    public static TimeSpan PreferWait(TimeSpan timeout) => timeout / 4 < MaxPreferWait ? timeout / 4 : MaxPreferWait;

    /// <summary>Whether <paramref name="member"/> may take a job that runs on <paramref name="where"/>.</summary>
    public static bool Allows(BackgroundPlace member, ThinkingRunsOn where)
    {
        ArgumentNullException.ThrowIfNull(member);
        return where?.Allows(member.Id, member.Smarts) ?? true;
    }

    /// <summary>Why no member may take a job that runs on <paramref name="where"/> and needs <paramref name="needs"/>, though
    /// other members could.</summary>
    public static string NoMember(ThinkingRunsOn where, ThinkingCapability needs) => where.Mode switch
    {
        ThinkingRunsOnMode.SmartOnly => $"Runs on is Smart only, and no Smart member can do {ThinkingJobResult.Describe(needs)}",
        ThinkingRunsOnMode.Members when where.Members.Count == 0 => "Runs on is These members, and no member is chosen",
        _ => $"Runs on is These members, and none of them can do {ThinkingJobResult.Describe(needs)}"
    };
}

/// <summary>Rolling reliability stats for one (member, job kind) pair (thinking-pool-status.json; never job text).</summary>
public sealed record ThinkingPoolReliability(string MemberId, string Member, string Kind, int Succeeded, int Failed, int Empty,
    int ReasoningExhausted, bool Deprioritized);

/// <summary>A member the board passes over until <paramref name="Until"/> for jobs that need at least <paramref name="Needs"/>,
/// because its computer refused such a request as invalid (<see cref="ThinkingAnswer.Refused"/>).</summary>
public sealed record ThinkingPoolRest(string Id, string Name, ThinkingCapability Needs, DateTimeOffset Until);

/// <summary>What the Thinking pool does now (no job text): its members, slots, the slot kept free for fast kinds, running and
/// waiting jobs by kind, and guidance. <see cref="Slots"/> and <see cref="Free"/> count the members whose computers answer now;
/// <see cref="ConfiguredSlots"/> counts every member. With the live floor: its level (<see cref="Floor"/>), the waiting jobs
/// held only because the conversation needs their members (<see cref="Held"/>: waiting for the conversation) and the jobs it
/// stopped since the floor last left Idle and in all (<see cref="StoppedNow"/>, <see cref="Stopped"/>).</summary>
public sealed record ThinkingPoolStatus(IReadOnlyList<ThinkingPoolMemberStatus> Members, int Slots, int Free, bool KeepsFastSlot,
    IReadOnlyDictionary<string, int> Running, IReadOnlyDictionary<string, int> Waiting, IReadOnlyList<string> Guidance)
{
    /// <summary>The slots of every member, online or not: the pool's slots when all its computers answer.</summary>
    public int ConfiguredSlots { get; init; }
    public string? Floor { get; init; }
    public IReadOnlyDictionary<string, int> Held { get; init; } = new Dictionary<string, int>();
    public IReadOnlyDictionary<string, int> StoppedNow { get; init; } = new Dictionary<string, int>();
    public IReadOnlyDictionary<string, int> Stopped { get; init; } = new Dictionary<string, int>();
    /// <summary>The members that share the live conversation's hardware (their place IDs).</summary>
    public IReadOnlyList<string> SharesLive { get; init; } = [];
    /// <summary>The members the board passes over for a while because their computer refused a request as invalid.</summary>
    public IReadOnlyList<ThinkingPoolRest> Resting { get; init; } = [];
    /// <summary>The line's rules now (<see cref="ThinkingJobBoard.Policy"/>).</summary>
    public ThinkingPoolPolicy Policy { get; init; } = ThinkingPoolPolicy.Default;
    /// <summary>Since the board started: jobs stopped for higher-priority work, priority raises after stops, and retries after a
    /// failure.</summary>
    public int StoppedForPriority { get; init; }
    public int Raised { get; init; }
    public int Retried { get; init; }
    /// <summary>The members whose providers limited requests: they wait, or run fewer jobs at once, for a while.</summary>
    public IReadOnlyList<ThinkingPoolCooling> Cooling { get; init; } = [];
    /// <summary>Where each kind runs now (<see cref="ThinkingJobBoard.RunsOn"/>), by kind name: any, prefer-smart, smart-only, members.</summary>
    public IReadOnlyDictionary<string, string> RunsOn { get; init; } = new Dictionary<string, string>();
    /// <summary>The latest jobs: where each went and why, newest first.</summary>
    public IReadOnlyList<ThinkingPoolPlacement> Placements { get; init; } = [];
    /// <summary>Rolling per-member, per-job-kind reliability stats; members that repeatedly fail or return empty for a kind are
    /// deprioritized for that kind.</summary>
    public IReadOnlyList<ThinkingPoolReliability> Reliability { get; init; } = [];
}

/// <summary>The Thinking pool's job board: one in-process board for every Thinking pool job. Members are places
/// (<see cref="BackgroundPlace"/>, with their slots and <see cref="BackgroundPlace.Can"/>); the board shares its
/// <see cref="BackgroundPlaces"/> with the conversation's background jobs (think_longer, research), so every pool job counts
/// against the same slots. A job goes to a free slot of a capable member (the one sharing least with the conversation first);
/// a busy, unavailable or failed member is passed over for the next; when all are busy it waits in line, highest priority first.
/// A member whose computer doesn't answer now (<see cref="BackgroundPlaces.Reachable"/>) gets no job and its slots leave the
/// pool's; a job waiting in line goes to it as soon as it answers again.
/// Long kinds never take the pool's last free slot while the pool has two or more slots. The live floor's rules
/// (<see cref="LiveFloorRules"/>, the broker's <see cref="BackgroundPlaces.Rules"/>) decide besides: a job they stop (or a member
/// whose computer holds its graphics card for a live turn, <see cref="ThinkingAnswer.HeldForLive"/>) waits in line again and runs
/// later, except a summary (<see cref="ThinkingJobKind.Digest"/>), which is dropped (<see cref="ThinkingJobOutcome.Preempted"/>).
/// A member whose computer refused a request as invalid (<see cref="ThinkingAnswer.Refused"/>) rests for
/// <see cref="RefusedRest"/>: the board gives it no job that needs at least what the refused job needed, so the pool never sends
/// that computer request after request it refuses.
/// The <see cref="Policy"/> adds: a job that finds no free slot stops a running job of lower priority (it keeps its priority,
/// waits at the front of the line for it and rises one priority after every RaiseAfterStops such stops), and a job that failed or
/// timed out is tried again up to Retries times at the priority it had.
/// A member whose provider limited a request (<see cref="ThinkingAnswer.RateLimited"/>) cools down and runs fewer jobs at once
/// (<see cref="Limits"/>): the job isn't counted as failed there, and it waits in line for that member or another while its
/// timeout allows, so a busy free cloud endpoint is asked again later instead of failing the job. Only after
/// <see cref="MaxLimitedAnswers"/> such answers from one member does the job count that member as failed.
/// Thread-safe.</summary>
public sealed class ThinkingJobBoard
{
    /// <summary>The wait before retrying a failed job: 5 seconds, doubled each time, up to 1 minute.</summary>
    public static TimeSpan FailureRetryWait(int retry) => TimeSpan.FromSeconds(Math.Min(60, 5 * Math.Pow(2, Math.Clamp(retry - 1, 0, 4))));
    /// <summary>How long a job waits before it asks a member again whose computer held its graphics card for a live turn.</summary>
    public static TimeSpan HeldRetry { get; } = TimeSpan.FromSeconds(1);
    /// <summary>How long a member whose computer refused a request as invalid gets no job that needs at least what that job
    /// needed: the refusal comes again for each such job until that computer and this PC run versions that agree.</summary>
    public static TimeSpan RefusedRest { get; } = TimeSpan.FromMinutes(10);
    /// <summary>How many times one job lets a member limit its requests before it counts that member as failed for the job.</summary>
    public const int MaxLimitedAnswers = 5;
    private readonly Func<IReadOnlyList<BackgroundPlace>> members;
    private readonly Func<BackgroundPlace, ThinkingJob, CancellationToken, Task<ThinkingAnswer>> run;
    private readonly TimeProvider clock;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ThinkingPoolRest> rests = new(StringComparer.Ordinal);
    private long number;

    /// <param name="members">The pool's members now (read on each call, so a settings change takes effect at once), whether their
    /// computers answer or not: the board passes over a member that doesn't answer (<see cref="BackgroundPlaces.Answers"/>) when
    /// it places a job, and a job waiting in line goes to it once it answers again.</param>
    /// <param name="run">Runs one attempt of a job on a member. It throws <see cref="OperationCanceledException"/> once its token
    /// is canceled; any other exception counts as a failed attempt.</param>
    public ThinkingJobBoard(BackgroundPlaces places, Func<IReadOnlyList<BackgroundPlace>> members,
        Func<BackgroundPlace, ThinkingJob, CancellationToken, Task<ThinkingAnswer>> run, TimeProvider? clock = null)
    {
        Places = places ?? throw new ArgumentNullException(nameof(places));
        this.members = members ?? throw new ArgumentNullException(nameof(members));
        this.run = run ?? throw new ArgumentNullException(nameof(run));
        this.clock = clock ?? TimeProvider.System;
        Limits = new(places.Reconsider, this.clock);
        places.SlotLimit = Limits.SlotsNow;
    }

    public BackgroundPlaces Places { get; }

    /// <summary>The line's rules (read on each job and each try, so a settings change takes effect at once).</summary>
    public Func<ThinkingPoolPolicy> Policy { get; set; } = () => ThinkingPoolPolicy.Off;

    /// <summary>Where each kind of job runs (Companion › Background thinking, Runs on; read on each job, so a settings change takes effect
    /// at once). A job's own <see cref="ThinkingJob.RunsOn"/> comes first. Default: any member.</summary>
    public Func<ThinkingJobKind, ThinkingRunsOn> RunsOn { get; set; } = _ => ThinkingRunsOn.Any;

    private int stoppedForPriority, raised, retried;
    /// <summary>The members whose providers limited requests: their waits and live slot limits (the broker obeys them).</summary>
    public ThinkingPoolLimits Limits { get; }

    /// <summary>Raised on the job's thread when a member's provider limited a request, after the board recorded it.</summary>
    public event Action<ThinkingPoolCooling>? Limited;

    private const int MaxPlacements = 16;
    private const int MaxReliabilitySamples = 20;
    private readonly Queue<ThinkingPoolPlacement> placements = new();
    private enum ReliabilityOutcome { Succeeded, Failed, Empty, ReasoningExhausted }
    private sealed class ReliabilityBucket(string memberName)
    {
        public string MemberName { get; set; } = memberName;
        public Queue<ReliabilityOutcome> Samples { get; } = new();
    }
    private readonly Dictionary<(string MemberId, ThinkingJobKind Kind), ReliabilityBucket> reliability = new();

    private void RecordReliability(BackgroundPlace member, ThinkingJobKind kind, ReliabilityOutcome outcome)
    {
        lock (reliability)
        {
            var key = (member.Id, kind);
            if (!reliability.TryGetValue(key, out var bucket))
                reliability[key] = bucket = new(member.Name);
            else
                bucket.MemberName = member.Name;
            bucket.Samples.Enqueue(outcome);
            while (bucket.Samples.Count > MaxReliabilitySamples) bucket.Samples.Dequeue();
        }
    }

    /// <summary>Whether <paramref name="memberId"/> has a poor recent track record for <paramref name="kind"/> (at least 3
    /// samples with >= 60% failure/empty rate, or >= 2 reasoning-cap exhaustions in the last 3 samples).</summary>
    public bool IsDeprioritized(string memberId, ThinkingJobKind kind)
    {
        lock (reliability)
        {
            if (!reliability.TryGetValue((memberId, kind), out var bucket)) return false;
            return BucketDeprioritized(bucket.Samples);
        }
    }

    private static bool BucketDeprioritized(Queue<ReliabilityOutcome> samples)
    {
        if (samples.Count < 2) return false;
        var recent3 = samples.TakeLast(3).ToArray();
        if (recent3.Count(o => o == ReliabilityOutcome.ReasoningExhausted) >= 2) return true;
        if (samples.Count < 3) return false;
        var bad = samples.Count(o => o != ReliabilityOutcome.Succeeded);
        return bad * 100 >= samples.Count * 60;
    }

    /// <summary>Rolling reliability snapshot across all observed (member, job kind) pairs.</summary>
    public IReadOnlyList<ThinkingPoolReliability> ReliabilitySnapshot()
    {
        lock (reliability)
        {
            return [.. reliability.Select(kv => new ThinkingPoolReliability(
                kv.Key.MemberId, kv.Value.MemberName, ThinkingJobKinds.Name(kv.Key.Kind),
                kv.Value.Samples.Count(o => o == ReliabilityOutcome.Succeeded),
                kv.Value.Samples.Count(o => o == ReliabilityOutcome.Failed),
                kv.Value.Samples.Count(o => o == ReliabilityOutcome.Empty),
                kv.Value.Samples.Count(o => o == ReliabilityOutcome.ReasoningExhausted),
                BucketDeprioritized(kv.Value.Samples)))
                .OrderBy(r => r.MemberId, StringComparer.Ordinal).ThenBy(r => r.Kind, StringComparer.Ordinal)];
        }
    }

    /// <summary>Every member, whether its computer answers now or not.</summary>
    public IReadOnlyList<BackgroundPlace> Members => members();

    /// <summary>The members whose computers answer now.</summary>
    public IReadOnlyList<BackgroundPlace> Online => [.. Members.Where(Places.Answers)];

    /// <summary>Raised on the job's thread when a member starts to rest (<see cref="RefusedRest"/>), after the board recorded it.</summary>
    public event Action<ThinkingPoolRest>? Rested;

    /// <summary>Whether a member that answers now can take a job of <paramref name="kind"/> that needs <paramref name="needs"/>,
    /// without posting it (no waiting and no slot taken): callers choose their fallback when it is false. <paramref name="where"/>
    /// is the job's own Runs on (null: the kind's).</summary>
    public bool CanRun(ThinkingJobKind kind, ThinkingCapability needs = ThinkingCapability.Text, ThinkingRunsOn? where = null)
    {
        var runsOn = where ?? RunsOn(kind);
        return Online.Any(member => Takes(member, kind, needs) && ThinkingRunsOnRules.Allows(member, runsOn));
    }

    /// <summary>Whether a member that can take such a job may start it now (it answers, and the live floor's rules allow it; no
    /// slot taken), so a caller doesn't prepare work no member would take before it is stale.</summary>
    public bool MayStartNow(ThinkingJobKind kind, ThinkingCapability needs = ThinkingCapability.Text, ThinkingRunsOn? where = null)
    {
        var rules = Places.Rules;
        var runsOn = where ?? RunsOn(kind);
        return Online.Any(member => Takes(member, kind, needs) && ThinkingRunsOnRules.Allows(member, runsOn) && Limits.SlotsNow(member) > 0 &&
            (rules?.MayStart(member, kind) ?? true));
    }

    /// <summary>Whether a member that answers and can take such a job shares no hardware with the live conversation (no slot taken).</summary>
    public bool CanRunBeside(ThinkingJobKind kind, ThinkingCapability needs = ThinkingCapability.Text, ThinkingRunsOn? where = null)
    {
        var rules = Places.Rules;
        var runsOn = where ?? RunsOn(kind);
        return Online.Any(member => Takes(member, kind, needs) && ThinkingRunsOnRules.Allows(member, runsOn) && rules?.Shares(member) != true);
    }

    /// <summary>The member a job of <paramref name="kind"/> needing <paramref name="needs"/> would go to first when every slot is
    /// free (the one sharing least with the conversation, one the live conversation doesn't use first while it isn't idle; with
    /// Prefer smart, the smartest of those), with its name and model; null when none that answers now can (no slot taken).</summary>
    public BackgroundPlace? Find(ThinkingJobKind kind, ThinkingCapability needs = ThinkingCapability.Text, ThinkingRunsOn? where = null)
    {
        var rules = Places.Rules;
        var runsOn = where ?? RunsOn(kind);
        var smartFirst = runsOn.Mode == ThinkingRunsOnMode.PreferSmart;
        return Online.Where(member => Takes(member, kind, needs) && ThinkingRunsOnRules.Allows(member, runsOn))
            .OrderBy(member => Limits.Cooling(member) ? 1 : 0)
            .ThenBy(member => IsDeprioritized(member.Id, kind) ? 1 : 0)
            .ThenBy(member => rules?.Avoid(member) == true ? 1 : 0).ThenByDescending(member => smartFirst ? (int)member.Smarts : 0)
            .ThenBy(member => member.Standing).FirstOrDefault();
    }

    // A member takes a job when the owner lets it take the job's kind (Quick jobs, Long jobs), it can do what the job needs, the
    // owner lets it receive the job's pictures or recordings, and it doesn't rest for such jobs.
    private bool Takes(BackgroundPlace member, ThinkingJobKind kind, ThinkingCapability needs) =>
        member.Takes(kind) && (member.Can & needs) == needs && member.MayReceive(needs) && !Rests(member, needs);

    // A member rests for the jobs that need at least what a job it refused needed, until its rest ends.
    private bool Rests(BackgroundPlace member, ThinkingCapability needs) =>
        rests.TryGetValue(member.Id, out var rest) && (needs & rest.Needs) == rest.Needs && rest.Until > clock.GetUtcNow();

    private void Rest(BackgroundPlace member, ThinkingCapability needs)
    {
        var now = clock.GetUtcNow();
        // A member that already rests for other jobs rests for what both refused jobs needed (the wider set of jobs).
        var rest = rests.AddOrUpdate(member.Id, _ => new(member.Id, member.Name, needs, now + RefusedRest),
            (_, old) => new(member.Id, member.Name, old.Until > now ? old.Needs & needs : needs, now + RefusedRest));
        Rested?.Invoke(rest);
    }

    /// <summary>Runs <paramref name="job"/> on the pool (see the class summary) and returns its result. A pool without a capable
    /// member that answers now returns <see cref="ThinkingJobOutcome.NoMember"/> at once. Canceling <paramref name="token"/>
    /// throws <see cref="OperationCanceledException"/>.</summary>
    public async Task<ThinkingJobResult> RunAsync(ThinkingJob job, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(job);
        job.Validate();
        token.ThrowIfCancellationRequested();
        var holder = $"{ThinkingJobKinds.Name(job.Kind)}-{Interlocked.Increment(ref number)}";
        if (holder.Length > 64) holder = holder[..64];
        var request = Places.Requests.Post(new(job.Kind, ThinkingRequestSource.Pool, holder)
        {
            Task = job.Label, Origin = job.Origin, Priority = (int)(job.Priority ?? ThinkingJobKinds.Priority(job.Kind)), Needs = job.Required,
            Timeout = job.Timeout, DropWhenStale = job.DropWhenStale, MaxOutputTokens = job.MaxOutputTokens, Reasoning = job.Reasoning,
            Tools = job.Tools.Count, Input = ThinkingRequestInput.Of(job)
        });
        try
        {
            var result = await RunJobAsync(job, holder, request, token).ConfigureAwait(false);
            request.Finish(result.Outcome switch
            {
                ThinkingJobOutcome.Succeeded => ThinkingRequestState.Succeeded,
                ThinkingJobOutcome.NoMember => ThinkingRequestState.NoMember,
                ThinkingJobOutcome.Stale => ThinkingRequestState.Stale,
                ThinkingJobOutcome.TimedOut => ThinkingRequestState.TimedOut,
                ThinkingJobOutcome.Preempted => ThinkingRequestState.Preempted,
                _ => ThinkingRequestState.Failed
            }, result.Problem, result.Text?.Length, result.Cut, result.Preemptions, result.Text);
            return result;
        }
        catch (OperationCanceledException)
        {
            request.Finish(ThinkingRequestState.Canceled, "its caller stopped waiting");
            throw;
        }
        catch (Exception error)
        {
            request.Finish(ThinkingRequestState.Failed, $"it failed ({error.GetType().Name})");
            throw;
        }
    }

    private async Task<ThinkingJobResult> RunJobAsync(ThinkingJob job, string holder, ThinkingRequest request, CancellationToken token)
    {
        var needs = job.Required;
        var pool = Members;
        var where = job.RunsOn ?? RunsOn(job.Kind);
        var capable = pool.Where(member => member.Takes(job.Kind) && (member.Can & needs) == needs).ToArray();
        if (capable.Length == 0) return Note(job, where, ThinkingJobResult.NoMember(needs));
        // The members that could do it are all external and may not receive pictures or recordings: the caller's fallback runs.
        if (!capable.Any(member => member.MayReceive(needs))) return Note(job, where, ThinkingJobResult.NoConsent(needs, capable));
        capable = [.. capable.Where(member => member.MayReceive(needs))];
        // Runs on: Smart only and These members keep the other members out (a step of its own, after what members take, can do
        // and may receive).
        var allowed = capable.Where(member => ThinkingRunsOnRules.Allows(member, where)).ToArray();
        if (allowed.Length == 0)
            return Note(job, where, new(ThinkingJobOutcome.NoMember, null, null, null, ThinkingRunsOnRules.NoMember(where, needs), 0));
        capable = allowed;
        // A computer that refused such a request as invalid gets no more of them until its rest ends; the caller's fallback runs.
        if (capable.All(member => Rests(member, needs)))
            return Note(job, where, new(ThinkingJobOutcome.NoMember, null, null, null,
                $"{string.Join(", ", capable.Select(member => member.Name))} refused such a request as invalid a short time ago", 0));
        capable = [.. capable.Where(member => !Rests(member, needs))];
        if (!capable.Any(Places.Answers)) return Note(job, where, ThinkingJobResult.Offline(needs));
        // A job dropped when stale doesn't wait for members whose providers ask Martlet to wait longer than it may: the caller's
        // fallback runs at once.
        if (job.DropWhenStale && Limits.Now(capable).Where(c => c.Until is not null).ToArray() is { Length: > 0 } cooling &&
            capable.Where(Places.Answers).All(member => cooling.Any(c => c.Id == member.Id && c.Until > clock.GetUtcNow() + job.Timeout)))
            return Note(job, where, new(ThinkingJobOutcome.NoMember, null, null, null, string.Join("; ", cooling.Select(c => c.Describe(clock.GetUtcNow()))), 0));
        var demand = ThinkingDemand.For(job.Kind, pool, job.Priority) with { SmartFirst = where.Mode == ThinkingRunsOnMode.PreferSmart };
        var priority = demand.Priority;
        var front = false;
        // Prefer smart: until this time the job waits only for the smartest members that answer; then any member it may use.
        var preferWait = ThinkingRunsOnRules.PreferWait(job.Timeout);
        DateTimeOffset? preferUntil = where.Mode == ThinkingRunsOnMode.PreferSmart ? clock.GetUtcNow() + preferWait : null;
        ThinkingSmarts? waitedFor = null;
        string? placed = null;
        using var stale = job.DropWhenStale ? new CancellationTokenSource(job.Timeout, clock) : new CancellationTokenSource();
        // Starts counting down at the first rate-limited answer (GiveUpWhenLimitedAfter); it stops the wait, not a running attempt.
        using var giveUp = new CancellationTokenSource(System.Threading.Timeout.InfiniteTimeSpan, clock);
        var startedAt = clock.GetUtcNow();
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(token, stale.Token, giveUp.Token);
        HashSet<string> tried = new(StringComparer.Ordinal);
        Dictionary<string, int> limited = new(StringComparer.Ordinal);
        ThinkingPoolCooling? cooled = null;
        string? problem = null;
        int attempts = 0, preemptions = 0, priorityStops = 0, retries = 0, conversationStops = 0;
        var activeJob = job;
        var bumpedBudget = false;
        ThinkingJobResult Ended(ThinkingJobResult result) => Note(job, where,
            result with { Preemptions = preemptions, PriorityStops = priorityStops, Retries = retries, Priority = priority, Placed = placed });
        ThinkingJobResult Stale()
        {
            // Every capable member was held for the live conversation (or it was stopped for it): say so.
            var rules = Places.Rules;
            var conversation = conversationStops > 0 || rules is not null && capable.All(member => !rules.MayStart(member, job.Kind));
            return Ended(new(ThinkingJobOutcome.Stale, null, null, null,
                conversation ? $"the conversation needed its members for more than {Wait(job.Timeout)}"
                : cooled is not null && giveUp.IsCancellationRequested
                    ? $"{cooled.Name} kept limiting requests, and no member came free within {Wait(job.GiveUpWhenLimitedAfter!.Value)}"
                : cooled is not null ? $"{cooled.Name} kept limiting requests, and no member came free within {Wait(job.Timeout)}"
                : priorityStops > 0 ? $"higher-priority work kept its members busy for more than {Wait(job.Timeout)}"
                : $"no member came free within {Wait(job.Timeout)}", attempts));
        }
        // Tries the job again at the priority it has now, on every member it may use, while the owner's retries allow it.
        bool Retry(ThinkingPoolPolicy policy)
        {
            if (retries >= Math.Clamp(policy.Retries, 0, ThinkingPoolSettings.MaxRetries) || stale.IsCancellationRequested ||
                !capable.Any(member => !Rests(member, needs))) return false;
            retries++;
            Interlocked.Increment(ref retried);
            tried.Clear();
            return true;
        }
        async Task<bool> BackoffAsync()
        {
            var wait = FailureRetryWait(retries);
            request.Say($"retry {retries}: waits {Wait(wait)} after failure");
            try
            {
                await Task.Delay(wait, clock, waiting.Token).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
        }
        while (true)
        {
            var policy = Policy();
            var left = capable.Where(member => !tried.Contains(member.Id) && !Rests(member, needs)).ToArray();
            if (left.Length == 0)
            {
                if (Retry(policy))
                {
                    if (!await BackoffAsync().ConfigureAwait(false)) return Stale();
                    continue;
                }
                return Ended(new(ThinkingJobOutcome.Failed, null, null, null, problem ?? "no member could do it", attempts));
            }
            // The members left are all offline (one may have stopped answering during the last attempt): don't wait for them.
            if (!left.Any(Places.Answers))
                return Ended(new(ThinkingJobOutcome.Failed, null, null, null, problem ?? "every member that could do it is offline", attempts));
            BackgroundPlaceLease lease;
            var asked = demand with { Priority = priority, PreemptsLower = policy.PreemptLowerPriority, Front = front };
            // Prefer smart: while its short wait lasts, only the smartest members that answer may take it. A member whose provider
            // asks Martlet to wait (no slot now) is passed over, as a busy one is after the wait.
            // Prefer members that are not deprioritized for this job kind when at least one reliable member answers.
            var choose = left;
            var reliable = left.Where(member => !IsDeprioritized(member.Id, job.Kind)).ToArray();
            if (reliable.Length > 0 && reliable.Length < left.Length && reliable.Any(Places.Answers))
                choose = reliable;
            ThinkingSmarts? top = null;
            if (preferUntil is { } until && clock.GetUtcNow() < until &&
                choose.Where(member => Places.Answers(member) && Limits.SlotsNow(member) > 0).ToArray() is { Length: > 0 } ready)
            {
                top = ready.Max(member => member.Smarts);
                if (choose.Any(member => member.Smarts < top)) choose = [.. choose.Where(member => member.Smarts >= top)];
                else top = null;
            }
            using (var prefer = top is null ? null : new CancellationTokenSource(preferUntil!.Value - clock.GetUtcNow(), clock))
            using (var asking = prefer is null ? null : CancellationTokenSource.CreateLinkedTokenSource(waiting.Token, prefer.Token))
            {
                try { lease = await Places.AcquireAsync(choose, holder, asking?.Token ?? waiting.Token, asked, preemptible: true).ConfigureAwait(false); }
                catch (OperationCanceledException) when (prefer?.IsCancellationRequested == true && !waiting.IsCancellationRequested)
                {
                    // None of the smartest came free in time: a less smart member may take it now.
                    waitedFor = top;
                    preferUntil = null;
                    continue;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Stale(); }
            }
            placed = Why(where, lease.Place, waitedFor, preferWait);
            front = false;
            var pause = false;
            using (lease)
            {
                var member = lease.Place;
                attempts++;
                request.Begin(member);
                using var limit = job.DropWhenStale ? CancellationTokenSource.CreateLinkedTokenSource(token, stale.Token)
                    : CancellationTokenSource.CreateLinkedTokenSource(token);
                if (!job.DropWhenStale) limit.CancelAfter(job.Timeout);
                // The live floor stops the attempt when the conversation needs the member (Stopping).
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, lease.Stopping);
                ThinkingAnswer answer;
                try { answer = await run(member, activeJob, attempt.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (OperationCanceledException) when (lease.StopRequested && !limit.IsCancellationRequested)
                {
                    answer = ThinkingAnswer.Failed(lease.StoppedForPriority ? $"higher-priority work needed {member.Name}"
                        : $"the conversation needed {member.Name}");
                }
                catch (OperationCanceledException)
                {
                    // An attempt that ran out of time is tried again while the retries allow it (never past a stale job's time).
                    if (Retry(policy))
                    {
                        request.End($"ran out of time on {member.Name}; tried again");
                    }
                    else return Ended(new(ThinkingJobOutcome.TimedOut, null, member.Id, member.Name,
                        $"it didn't finish within {Wait(job.Timeout)}", attempts));
                    // Release the slot before waiting.
                    lease.Dispose();
                    if (!await BackoffAsync().ConfigureAwait(false)) return Stale();
                    continue;
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    answer = ThinkingAnswer.Failed($"{member.Name} failed ({error.GetType().Name})");
                }
                if (answer.Text is { Length: > 0 } text)
                {
                    Limits.Succeeded(member);
                    RecordReliability(member, job.Kind, ReliabilityOutcome.Succeeded);
                    return Ended(new(ThinkingJobOutcome.Succeeded, text, member.Id, member.Name, null, attempts, answer.Cut) { Model = member.Model });
                }
                if (lease.StoppedForPriority)
                {
                    // Higher-priority work took the slot: the job keeps its priority and waits at the front of the line for it, and
                    // after every RaiseAfterStops such stops its priority goes up by one, until it completes.
                    preemptions++;
                    priorityStops++;
                    Interlocked.Increment(ref stoppedForPriority);
                    if (priorityStops % Math.Max(1, policy.RaiseAfterStops) == 0)
                    {
                        priority++;
                        Interlocked.Increment(ref raised);
                    }
                    front = true;
                    request.End($"higher-priority work needed {member.Name}; it waits at the front of its priority ({priority})",
                        paused: true, preempted: true);
                }
                else if (lease.StopRequested || answer.HeldForLive)
                {
                    preemptions++;
                    conversationStops++;
                    // A summary is only worth its moment; every other kind waits in line again, where the rules allow.
                    if (job.Kind == ThinkingJobKind.Digest)
                        return Ended(new(ThinkingJobOutcome.Preempted, null, member.Id, member.Name,
                            answer.Problem ?? $"the conversation needed {member.Name}", attempts));
                    // A member whose computer refused because a live turn holds its graphics card is asked again a moment later.
                    pause = !lease.StopRequested;
                    request.End(lease.StopRequested ? $"the conversation needed {member.Name}" : answer.Problem ?? $"{member.Name} kept its graphics card for a live turn",
                        paused: true, preempted: true);
                }
                else if (answer.RateLimited)
                {
                    // Not a failure: the member cools down and the job waits in line for it (or takes another member), unless the
                    // member kept limiting this job's requests.
                    problem = answer.Problem ?? $"{member.Name} is limiting requests";
                    cooled = Limits.Limited(member, answer.RetryAfter, problem);
                    Limited?.Invoke(cooled);
                    if (job.GiveUpWhenLimitedAfter is { } giveUpAfter)
                        giveUp.CancelAfter(giveUpAfter - (clock.GetUtcNow() - startedAt) is var remaining && remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
                    if ((limited[member.Id] = limited.GetValueOrDefault(member.Id) + 1) >= MaxLimitedAnswers)
                    {
                        problem = $"{member.Name} kept limiting requests";
                        tried.Add(member.Id);
                    }
                    request.End(cooled.Describe(clock.GetUtcNow()), paused: true);
                }
                else if (answer.ReasoningExhausted)
                {
                    problem = answer.Problem ?? $"{member.Name} spent its token budget on hidden thinking";
                    RecordReliability(member, job.Kind, ReliabilityOutcome.ReasoningExhausted);
                    if (!bumpedBudget && activeJob.MaxOutputTokens < 2_048)
                    {
                        bumpedBudget = true;
                        activeJob = activeJob with { MaxOutputTokens = Math.Min(4_096, Math.Max(activeJob.MaxOutputTokens * 3, 2_048)) };
                        request.End($"{problem}; retrying with {activeJob.MaxOutputTokens} tokens", paused: true);
                    }
                    else
                    {
                        tried.Add(member.Id);
                        request.End(problem);
                    }
                }
                else
                {
                    problem = answer.Problem ?? $"{member.Name} came back empty";
                    RecordReliability(member, job.Kind, answer.Problem is null ? ReliabilityOutcome.Empty : ReliabilityOutcome.Failed);
                    tried.Add(member.Id);
                    if (answer.Refused) Rest(member, needs);
                    request.End(problem);
                }
            }
            if (!pause) continue;
            try { await Task.Delay(HeldRetry, clock, waiting.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Stale(); }
        }
    }

    private static string Wait(TimeSpan time) => time < TimeSpan.FromSeconds(1) ? $"{time.TotalMilliseconds:0} ms" : BackgroundJobs.Duration(time);

    // Why a job went to member, as its Runs on says.
    private static string Why(ThinkingRunsOn where, BackgroundPlace member, ThinkingSmarts? waitedFor, TimeSpan preferWait) => where.Mode switch
    {
        ThinkingRunsOnMode.SmartOnly => $"Smart only: {member.Name} is Smart",
        ThinkingRunsOnMode.Members => $"These members: {member.Name} is one of them",
        ThinkingRunsOnMode.PreferSmart when waitedFor is { } wanted && member.Smarts < wanted =>
            $"Prefer smart: no {wanted} member came free within {Wait(preferWait)}, so a {member.Smarts} one",
        ThinkingRunsOnMode.PreferSmart => $"Prefer smart: {member.Name} ({member.Smarts}) is the smartest member that came free",
        _ => "Any member: the free member that shares least with the conversation"
    };

    // Keeps where a job went and why (the latest few, for the status file), and gives back its result with its Runs on.
    private ThinkingJobResult Note(ThinkingJob job, ThinkingRunsOn where, ThinkingJobResult result)
    {
        var noted = result with { RunsOn = where.Name };
        var smarts = noted.MemberId is { } id ? Members.FirstOrDefault(member => member.Id == id)?.Smarts : null;
        lock (placements)
        {
            placements.Enqueue(new(clock.GetUtcNow(), ThinkingJobKinds.Name(job.Kind), where.Name, noted.MemberId, noted.Member, smarts,
                noted.Outcome.ToString(), noted.Placed ?? noted.Problem ?? ""));
            while (placements.Count > MaxPlacements) placements.Dequeue();
        }
        return noted;
    }

    /// <summary>What the pool does now, with guidance in plain words.</summary>
    public ThinkingPoolStatus Status()
    {
        var pool = Members;
        var now = clock.GetUtcNow();
        var status = Describe(pool, Places);
        var cooling = Limits.Now(pool);
        return status with
        {
            Policy = Policy(),
            RunsOn = ThinkingJobKinds.All.ToDictionary(ThinkingJobKinds.Name, kind => RunsOn(kind).Name),
            Placements = Placed(),
            Reliability = ReliabilitySnapshot(),
            StoppedForPriority = Volatile.Read(ref stoppedForPriority), Raised = Volatile.Read(ref raised), Retried = Volatile.Read(ref retried),
            Resting = [.. rests.Values.Where(rest => rest.Until > now && pool.Any(member => member.Id == rest.Id)).OrderBy(rest => rest.Id, StringComparer.Ordinal)],
            Members = [.. status.Members.Select(m => cooling.FirstOrDefault(c => c.Id == m.Id) is { } c ? m with { CoolsUntil = c.Until } : m)],
            Cooling = cooling,
            Guidance = [.. status.Guidance, .. cooling.Select(c => c.Describe(now) + ".")]
        };
    }

    /// <summary>The latest jobs: where each went and why, newest first (no job text).</summary>
    public IReadOnlyList<ThinkingPoolPlacement> Placed()
    {
        lock (placements) return [.. placements.Reverse()];
    }

    /// <summary>The status of <paramref name="pool"/> on <paramref name="places"/>.</summary>
    public static ThinkingPoolStatus Describe(IReadOnlyList<BackgroundPlace> pool, BackgroundPlaces places)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(places);
        var leases = places.Leases;
        var members = pool.Select(member => new ThinkingPoolMemberStatus(member.Id, member.Name, member.Slots,
            Math.Min(member.Slots, leases.Where(l => l.Place.Id == member.Id).Sum(l => l.Whole ? member.Slots : 1)), member.Can, member.Rank)
        {
            Online = places.Answers(member), Media = member.Media, SlotsNow = places.Room(member), Smarts = member.Smarts
        }).ToArray();
        var online = members.Where(m => m.Online).ToArray();
        var slots = online.Sum(m => m.Slots);
        var free = online.Sum(m => m.Slots - m.Used);
        var ids = pool.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        Dictionary<string, int> running = new(StringComparer.Ordinal), waiting = new(StringComparer.Ordinal), held = new(StringComparer.Ordinal);
        foreach (var lease in leases.Where(l => ids.Contains(l.Place.Id) && l.Kind is not null))
            running[ThinkingJobKinds.Name(lease.Kind!.Value)] = running.GetValueOrDefault(ThinkingJobKinds.Name(lease.Kind!.Value)) + 1;
        foreach (var kind in places.WaitingKinds)
            waiting[ThinkingJobKinds.Name(kind)] = waiting.GetValueOrDefault(ThinkingJobKinds.Name(kind)) + 1;
        foreach (var kind in places.HeldKinds)
            held[ThinkingJobKinds.Name(kind)] = held.GetValueOrDefault(ThinkingJobKinds.Name(kind)) + 1;
        var rules = places.Rules;
        var floor = rules as LiveFloorRules;
        return new(members, slots, free, slots >= 2, running, waiting, Guidance(members))
        {
            ConfiguredSlots = members.Sum(m => m.Slots),
            Floor = floor?.Floor.Level.ToString(), Held = held,
            StoppedNow = floor?.Period.Stopped ?? LiveFloorCounts.Empty.Stopped, Stopped = floor?.Total.Stopped ?? LiveFloorCounts.Empty.Stopped,
            SharesLive = rules is null ? [] : [.. pool.Where(rules.Shares).Select(p => p.Id)]
        };
    }
    /// <summary>Plain-words guidance for a pool of <paramref name="members"/>: the slots of the members that answer now, and which
    /// members are offline.</summary>
    public static IReadOnlyList<string> Guidance(IReadOnlyList<ThinkingPoolMemberStatus> members)
    {
        var online = members.Where(m => m.Online).ToArray();
        var away = members.Where(m => !m.Online).ToArray();
        var slots = online.Sum(m => m.Slots);
        List<string> notes = [];
        if (members.Count == 0)
            notes.Add("The Thinking pool has no member: thinking longer and research use the conversation model when that is allowed, " +
                "and screen and sound summaries and the judges use their own simple rules.");
        else if (online.Length == 0)
            notes.Add($"Every Thinking pool computer is offline ({Names(away)}): thinking longer and research use the conversation model " +
                "when that is allowed, and screen and sound summaries and the judges use their own simple rules until one answers again.");
        else if (slots == 1)
            notes.Add(away.Length > 0 ? "1 slot answers now: long thinking can delay screen and sound summaries until more answer."
                : "1 slot: long thinking can delay screen and sound summaries; add a second slot for the full experience.");
        else
            notes.Add($"{slots} slots: one stays free for quick jobs (judges and summaries) while long thinking runs.");
        if (online.Length > 0 && away.Length > 0)
            notes.Add($"{Names(away)} {(away.Length == 1 ? "is" : "are")} offline: {slots} of {members.Sum(m => m.Slots)} slots answer now, " +
                "and the others come back when their computers answer again.");
        if (online.Length > 0 && !online.Any(m => m.Can.HasFlag(ThinkingCapability.Vision)))
            notes.Add(members.Any(m => m.Can.HasFlag(ThinkingCapability.Vision))
                ? "No member that answers now sees pictures: screen summaries go only to your image model (Companion › Vision) until one does."
                : "No member sees pictures: screen summaries go only to your image model (Companion › Vision). Add a member with a vision model.");
        if (online.Length > 0 && !online.Any(m => m.Can.HasFlag(ThinkingCapability.Audio)))
            notes.Add(members.Any(m => m.Can.HasFlag(ThinkingCapability.Audio))
                ? "No member that answers now hears recordings: PC sound descriptions go to your audio model (Companion › Hearing), else " +
                  "the sound tagger on this PC, until one does."
                : "No member hears recordings: PC sound descriptions go to your audio model (Companion › Hearing), else the sound tagger on this PC.");
        // Members that see or hear but are external and may not receive pictures and recordings (the owner's box unticked).
        var withheld = online.Where(m => !m.Media && (m.Can & ThinkingPoolMedia.Needs) != 0).ToArray();
        string[] lost = [.. online.Any(m => m.Can.HasFlag(ThinkingCapability.Vision)) &&
                !online.Any(m => m.Media && m.Can.HasFlag(ThinkingCapability.Vision)) ? ["pictures"] : Array.Empty<string>(),
            .. online.Any(m => m.Can.HasFlag(ThinkingCapability.Audio)) &&
                !online.Any(m => m.Media && m.Can.HasFlag(ThinkingCapability.Audio)) ? ["recordings"] : Array.Empty<string>()];
        if (lost.Length > 0)
            notes.Add($"No member may receive {string.Join(" or ", lost)}: {ThinkingPoolMedia.Names(withheld.Select(m => m.Name))} " +
                $"{(withheld.Select(m => m.Name).Distinct().Count() == 1 ? "is" : "are")} outside this PC and your paired computers, so jobs with " +
                "a screenshot or a recording use their simple rules. Tick May receive pictures and recordings on Companion › Background thinking to allow it.");
        return notes;
    }

    private static string Names(IReadOnlyList<ThinkingPoolMemberStatus> members)
    {
        var names = members.Select(m => m.Name).Distinct(StringComparer.Ordinal).ToArray();
        return names.Length == 1 ? names[0] : $"{string.Join(", ", names[..^1])} and {names[^1]}";
    }

    public override string ToString() => nameof(ThinkingJobBoard);
}

/// <summary>What a Thinking pool member can do (<see cref="ModelSenses"/>, <see cref="SenseUse.Pool"/>): pictures and recordings
/// only when its model is known to take them, the same facts for a model on an endpoint and on a paired computer (Test vision
/// counts there too). Recordings only on an OpenAI-compatible endpoint: the pool's runner doesn't check whether a paired computer's
/// Martlet is new enough for recordings, as the Hearing list's does. Tool calls unless its model is known not to call them (a
/// paired computer's gateway carries none).</summary>
public static class ThinkingPoolCapabilities
{
    public static ThinkingCapability For(DeepThinkingSettings member, ModelAbilities? abilities = null)
    {
        ArgumentNullException.ThrowIfNull(member);
        var senses = ModelSenses.For(member, abilities);
        var can = ThinkingCapability.Text;
        if (senses.CallsTools) can |= ThinkingCapability.Tools;
        if (senses.Takes(SenseKind.Image, SenseUse.Pool)) can |= ThinkingCapability.Vision;
        if (member.Place == DeepThinkingPlace.Endpoint && senses.Takes(SenseKind.Audio, SenseUse.Pool)) can |= ThinkingCapability.Audio;
        return can;
    }
}
