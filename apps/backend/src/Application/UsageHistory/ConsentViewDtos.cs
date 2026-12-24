using System.Collections.Generic;

namespace SessionInsights.Application.UsageHistory;

/// <summary>What <c>GET /api/v1/usage-history/consent</c> answers (#555): per kind the question and its text, and what the own sessions need.</summary>
public sealed record ConsentViewDto(ConsentKindViewDto UsageHistory, ConsentKindViewDto AgentNames, OwnSessionsViewDto OwnSessions);

/// <summary>
/// One consent kind. <see cref="Version"/>, <see cref="Revision"/>, <see cref="Variant"/> and <see cref="Form"/> name the text in
/// <see cref="Text"/>; an answer sends them back, so that the record names the text the user saw.
/// </summary>
public sealed record ConsentKindViewDto(
    string State,
    bool Asks,
    int Version,
    int Revision,
    string Variant,
    string Form,
    ConsentTextDto Text);

public sealed record ConsentTextDto(
    string Title,
    string VersionLabel,
    IReadOnlyList<ConsentTextPartDto> Parts,
    IReadOnlyList<ConsentTextSectionDto> MoreInformation);

/// <summary>
/// One paragraph of the first layer; <see cref="Label"/> is null for a paragraph without one. A screen shows a <see cref="Strong"/>
/// paragraph in bold as a whole.
/// </summary>
public sealed record ConsentTextPartDto(string? Label, string Text, bool Strong);

public sealed record ConsentTextSectionDto(string Heading, string Text);

public sealed record OwnSessionsViewDto(
    bool FlagRaised,
    bool Confirmable,
    bool Paused,
    IReadOnlyList<RaisedFolderDto> Raised,
    OwnSessionsBlockDto? Block,
    PausedBannerDto? Banner,
    IReadOnlyList<ConsentNoticeDto> Notices);

public sealed record RaisedFolderDto(string Source, string Kind, string Reason);

public sealed record OwnSessionsBlockDto(string Heading, string Warning, string Confirmation, string Consequence, string Record);

public sealed record PausedBannerDto(string Title, string Context);

public sealed record ConsentNoticeDto(string Id, string Text);
