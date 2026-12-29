using System;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Threading.Tasks;
using SessionInsights.Application.Insights;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Consent;
using SessionInsights.Infrastructure.Insights;
using SessionInsights.Infrastructure.Tests.Snapshots;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Insights;

/// <summary>The stand-in for a process that stops: nothing catches it.</summary>
internal sealed class Crash : Exception;

/// <summary>A <see cref="PromptStoreFixture"/> whose moves, deletes and reads a test can watch or fail, with real consent answers.</summary>
internal sealed class WithdrawalFixture
{
    private const string Kind = InsightsConsentKinds.PromptRecords;

    public const string December = @"prompts\2026-12.jsonl";
    public const string Cleared = @"prompts\cleared.json";
    public const string Marker = "prompts.delete-pending";
    public const string Done = "prompts.withdraw-done";

    public WithdrawalFixture(bool startupFinished = true)
    {
        F = new PromptStoreFixture(wrap: fs => new HookedFileSystem(fs, File = new HookedFile(fs), fs.Directory), startupFinished: startupFinished);
    }

    public PromptStoreFixture F { get; }

    public HookedFile File { get; private set; } = null!;

    /// <summary>The time of the answer given at <paramref name="minute"/>, as it is written.</summary>
    public static string Time(int minute) => KindWithdrawal.Text(new DateTimeOffset(2026, 12, 1, 10, minute, 0, 70, TimeSpan.Zero));

    public static string Watermark(string time) => $$"""{"clearedAt":"{{time}}","schemaVersion":1}""";

    public void Answer(ConsentAction action, int minute)
    {
        var record = F.Record.Load();
        var at = DateTimeOffset.Parse(Time(minute), System.Globalization.CultureInfo.InvariantCulture);
        record.Append(Kind, new ConsentAnswer(action, 1, at, null, null, null, null, null));
        F.Record.Write(record).ShouldBeTrue();
        if (action == ConsentAction.Give)
        {
            F.Gate.Given.Add(Kind);
        }
        else if (action == ConsentAction.Withdraw)
        {
            F.Gate.Given.Remove(Kind);
        }
    }

    /// <summary>A given kind with one stored row.</summary>
    public async Task GiveAndStoreAsync()
    {
        Answer(ConsentAction.Give, 1);
        (await F.Write(PromptStoreFixture.Draft())).ShouldBe(InsightsWriteResult.Written);
    }

    public ConsentTimeState ClearedInRecord => F.Record.Load().ReadClearedAt(Kind).State;

    public DateTimeOffset? ClearedAtInRecord => F.Record.Load().ReadClearedAt(Kind).At;

    public string? DoneText => F.Has(Done) ? F.Text(Done) : null;

    public static string DoneFor(int minute) => $$"""{"withdrawnAt":"{{Time(minute)}}"}""";

    public void FailDeleteOf(string fileName) => File.BeforeDelete = path =>
    {
        if (path.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("held");
        }
    };

    /// <summary>The next reads of a file meet a sharing violation: all of them, or only the one numbered <paramref name="only"/>.</summary>
    public void InUse(string fileName, int? only = null)
    {
        var reads = 0;
        File.BeforeReadAllText = path =>
        {
            if (path.EndsWith(fileName, StringComparison.OrdinalIgnoreCase) && (++reads == only || only is null))
            {
                throw new IOException("in use", unchecked((int)0x80070020));
            }
        };
    }

    public void Free()
    {
        File.BeforeDelete = null;
        File.BeforeMove = null;
        File.BeforeReadAllText = null;
    }

    public void ShouldHoldNothingOfTheKind()
    {
        F.Fs.Directory.Exists(F.At("prompts")).ShouldBeFalse();
        F.Has(Marker).ShouldBeFalse();
        F.Has(Marker + ".tmp").ShouldBeFalse();
        ClearedInRecord.ShouldBe(ConsentTimeState.None);
    }

    public Task Withdraw() => F.Store.WithdrawDeleteAsync(TestContext.Current.CancellationToken);
}
