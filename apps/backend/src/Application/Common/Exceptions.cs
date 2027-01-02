using System;

namespace SessionInsights.Application.Common;

public sealed class NotFoundException(string message) : Exception(message);

/// <summary>Maps to 409. The optional code lets clients tell recoverable conflicts apart (e.g. session_active).</summary>
public sealed class ConflictException(string message, string? code = null) : Exception(message)
{
    public string? Code { get; } = code;
}

/// <summary>Maps to 422: the request is well-formed but cannot be carried out in the current state.</summary>
/// <param name="message">The reason, shown to the user.</param>
/// <param name="savedCopyMayRemain">True when an AI run left a copy in the CLI's own history that could not be confirmed as deleted.</param>
public sealed class UnprocessableException(string message, bool savedCopyMayRemain = false) : Exception(message)
{
    public bool SavedCopyMayRemain { get; } = savedCopyMayRemain;
}

public sealed class RequestValidationException(string message) : Exception(message);
