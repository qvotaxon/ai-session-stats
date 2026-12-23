using System;
using System.IO;
using Microsoft.Extensions.Options;
using SessionInsights.Application.Common;
using SessionInsights.Application.Snapshots;
using SessionInsights.Infrastructure.Common;
using Shouldly;
using Xunit;

namespace SessionInsights.Infrastructure.Tests.Common;

/// <summary>
/// The failure path of the reader still says that a synchronised data folder is synchronised (issue #663). The reader reads the process
/// environment, so these tests set <c>OneDrive</c> and put it back. Made-up folders only.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class FolderFlagsReaderEnvironmentTests
{
    private const string SynchronisedFolder = @"C:\example\synced";
    private const string SynchronisedRoot = SynchronisedFolder + @"\SessionInsights";
    private const string PlainRoot = @"C:\example\plain\SessionInsights";

    private static FolderFlagsReader FailingReader(string? dataRoot, bool network = false) =>
        new(
            Options.Create(new SessionInsightsOptions { DataRoot = dataRoot }),
            _ => throw new InvalidOperationException("probe"),
            _ => network,
            new ListLogger<FolderFlagsReader>());

    private static void WithOneDrive(string folder, Action assert)
    {
        var before = Environment.GetEnvironmentVariable("OneDrive");
        try
        {
            Environment.SetEnvironmentVariable("OneDrive", folder);
            assert();
        }
        finally
        {
            Environment.SetEnvironmentVariable("OneDrive", before);
        }
    }

    [Fact]
    public void Read_ProbeThrows_DataRootUnderOneDrive_SelectsTheSynchronisedVariant() =>
        WithOneDrive(SynchronisedFolder, () =>
            ConsentTexts.VariantFor(FailingReader(SynchronisedRoot).Read()).ShouldBe(ConsentTextVariant.SynchronisedFolder));

    [Fact]
    public void Read_ProbeThrows_DefaultDataRootUnderOneDrive_SelectsTheSynchronisedDefaultVariant() =>
        WithOneDrive(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), () =>
            ConsentTexts.VariantFor(FailingReader(null).Read()).ShouldBe(ConsentTextVariant.SynchronisedDefaultFolder));

    [Fact]
    public void ReadSources_ProbeThrows_DataRootUnderOneDrive_SaysSynchronisedAndStaysUnconfirmable() =>
        WithOneDrive(SynchronisedFolder, () =>
        {
            var reading = FailingReader(SynchronisedRoot).ReadSources();

            reading.Flags.DataRootSynchronised.ShouldBeTrue();
            reading.Confirmable.ShouldBeFalse();
        });

    [Fact]
    public void Read_ProbeThrows_DataRootNotSynchronised_StaysConfigured() =>
        WithOneDrive(SynchronisedFolder, () =>
        {
            var flags = FailingReader(PlainRoot).Read();

            flags.DataRootSynchronised.ShouldBeFalse();
            ConsentTexts.VariantFor(flags).ShouldBe(ConsentTextVariant.ConfiguredFolder);
        });

    [Fact]
    public void Read_ProbeThrows_SynchronisedNetworkDataRoot_SelectsTheNetworkVariant() =>
        WithOneDrive(SynchronisedFolder, () =>
            ConsentTexts.VariantFor(FailingReader(SynchronisedRoot, network: true).Read()).ShouldBe(ConsentTextVariant.NetworkFolder));
}
