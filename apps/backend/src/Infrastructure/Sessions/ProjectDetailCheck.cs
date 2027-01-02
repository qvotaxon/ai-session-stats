using System;
using System.Collections.Generic;
using System.Collections.Frozen;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SessionInsights.Domain.Sessions;

namespace SessionInsights.Infrastructure.Sessions;

/// <summary>
/// Finds words of the analysed project in the text of a proposed skill (#55): the name of its folder, or a word of 6 or more characters
/// from a session title that is not a common English word. A hit is a hint for the user, never proof: the candidate is kept and marked.
/// </summary>
internal sealed partial class ProjectDetailCheck
{
    private const int MinTitleWordLength = 6;

    // A shorter folder name must stand on its own or start and end at a capital, or "api" would be found in "capital".
    private const int MinLengthInsideWord = 6;

    private readonly Regex[] folderNames;
    private readonly HashSet<string> titleWords;

    /// <param name="sessions">The sessions whose requests were sent.</param>
    public ProjectDetailCheck(IReadOnlyCollection<Session> sessions)
    {
        folderNames = [.. sessions
            .Select(session => FolderName(session.Cwd))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(NamePattern)
            .OfType<Regex>()];
        titleWords = sessions
            .SelectMany(session => WordsOf(session.Title))
            .Where(word => word.Length >= MinTitleWordLength && !IsCommon(word))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public bool MayHoldProjectDetails(params IReadOnlyList<string> texts) =>
        texts.Select(Composed).Any(text => folderNames.Any(name => name.IsMatch(text)) || titleWords.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase)));

    // The recorded folder can come from another system, so both separators count whatever this one uses. A drive is no folder name.
    private static string? FolderName(string? cwd) =>
        cwd?.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() is { } name
        && !name.EndsWith(':')
            ? Composed(name)
            : null;

    // One accented letter can be written as one character or as two. A title or skill text that is cut at its maximum length can end in
    // half an emoji, which Normalize refuses, so the UTF-8 round trip first turns that half into U+FFFD. It refuses U+FFFE as well.
    private static string Composed(string text) =>
        Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text)).Replace('\uFFFE', '\uFFFD').Normalize(NormalizationForm.FormC);

    // The name also counts when it is written another way: "shopping-list", "ShoppingList" and "shopping list" are one name.
    private static Regex? NamePattern(string folder)
    {
        var parts = NamePart().Matches(folder).Select(part => part.Value).ToArray();
        if (parts.Length == 0)
        {
            return null;
        }

        var name = $"(?i:{string.Join(@"[\W_]*", parts)})";
        var capital = @"(?<=[\p{Ll}\p{N}])(?=\p{Lu})";
        return new Regex(
            parts.Sum(part => part.Length) >= MinLengthInsideWord
                ? name
                : $@"(?:(?<![\p{{L}}\p{{N}}])|{capital}){name}(?:(?![\p{{L}}\p{{N}}])|{capital})",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
    }

    private static IEnumerable<string> WordsOf(string? text) => Word().Matches(Composed(text ?? string.Empty)).Select(match => match.Value);

    private static bool IsCommon(string word) =>
        CommonWords.Contains(word)
        || BaseForms(word).Any(CommonWords.Contains);

    private static IEnumerable<string> BaseForms(string word)
    {
        foreach (var ending in (string[])["s", "es", "d", "ed", "r", "er", "ing", "ly", "ally"])
        {
            if (word.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
            {
                var stem = word[..^ending.Length];
                yield return stem;

                // "running", "stopped"
                if (stem.Length > 2 && char.ToUpperInvariant(stem[^1]) == char.ToUpperInvariant(stem[^2]))
                {
                    yield return stem[..^1];
                }
            }
        }

        // "queries", "applied"
        if (word.EndsWith("ies", StringComparison.OrdinalIgnoreCase) || word.EndsWith("ied", StringComparison.OrdinalIgnoreCase))
        {
            yield return word[..^3] + "y";
        }

        if (word.EndsWith("ing", StringComparison.OrdinalIgnoreCase))
        {
            yield return word[..^3] + "e";
        }
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    [GeneratedRegex(@"\p{Lu}+(?!\p{Ll})|\p{Lu}?\p{Ll}+|\p{N}+|\p{L}+", RegexOptions.CultureInvariant)]
    private static partial Regex NamePart();

    // Base forms; BaseForms covers the usual endings. General words and general development words only.
    private static readonly FrozenSet<string> CommonWords = """
        about above accept access account across action active actual add address adjust admin after again against agent align
        allow almost already also always analysis analyze another answer anything app application apply approach approve archive
        around article ask assign attach audit authenticate authentication author authorization authorize automate automatic automation available avoid backend background backup badge base
        basic because become before begin behavior behaviour behind below better between block board both branch break bring
        browser budget buffer bug build bundle button cache calculate calendar call cancel capture card care carry case category
        cause change channel chapter chart chat check checklist child choice choose class clean clear click client clone close cloud
        cluster code collect color column combine command comment commit common company compare compile complete component compute
        concept condition config configuration configure confirm conflict connect connection consider console consistent content
        context continue contract control convert copy correct count cover coverage crash create current custom customer daily
        dashboard data database date debug decide decision default define delete deliver demo depend dependency deploy deployment
        describe description design desktop detail detect develop developer development device diagram dialog differ difference
        different direct directory disable discuss display distribute document documentation domain double download draft drive
        during each earlier edit editor effect effort either element email empty enable encode endpoint engine english enough
        ensure enter entity entry environment equal error estimate evaluate event every everything exact example except exception
        exchange execute exist expand expect expected experience experiment explain explore export express extend extension extra
        extract factor fail failure family feature feedback fetch field figure file fill filter final find finish first fix flow folder
        follow force form format forward found frame framework frequent friend from frontend full function further future gather
        general generate generic global good group grow guide handle happen hard hardware have header health height help helper hidden
        high history hold host however identify ignore image implement implementation import important improve improvement include
        incorrect increase index individual info information initial input insert inside inspect install instance instead
        instruction integrate integration interface internal into introduce invalid invoice investigate issue item iterate job join
        keep keyword know label language large later latest launch layer layout lead learn leave length less level library light
        limit line link list listen little load local locate location log logic long look loop machine main maintain make manage
        management manager manual map mark markdown master match material matter maximum meaning measure meeting member memory menu
        merge message method metric middle migrate migration minimum minor minute missing mobile mock mode model modern modify
        module moment monitor month more most move multiple name native navigate need network never new next nothing notice
        notification number object observe obsolete office often online only open operate operation optimize option order
        organization organize origin original other otherwise outdated outline output outside over overview own package page panel
        parameter parent parse part partial party pass password past patch path pattern pause people perform performance period
        permission person phase picture piece pipeline place plan platform please plugin point policy popular position possible post
        prefer prepare present preview previous price primary print priority private problem procedure proceed process produce
        product production profile program progress project prompt proper property propose protect protocol prototype provide
        provider public publish pull purpose push quality query question queue quick random range rate rather reach read ready real
        reason rebase receive recent recipe recommend record recover reduce refactor refer reference refresh region register
        regression regular reject relate related relation release relevant reload remain remember reminder remote remove rename
        render repair repeat replace reply report repository request require requirement research reset resolve resource respond
        response restart restore result retry return reuse revert review revise rewrite role rollback root route routine rule run
        runtime safe sample save scale scan schedule schema scope screen script search second secret section secure security select
        send separate sequence series server service session setting settings setup several share short should show side sign signal
        similar simple simplify since single site size skill small smart snapshot software solution solve some something sort source
        space special specific specify speed split sprint stage standard start state statement static statistic status step still
        stop storage store strategy stream street strict string strong structure student style subject submit success successful
        suggest suggestion suite summarize summary supply support sure surface switch symbol sync system table target task team
        technical technique technology template terminal test text thank their them theme then there these thing think thread through
        ticket time timeline timeout title today together token tomorrow tool topic total touch toward track traffic train transfer
        transform translate translation tree trigger trouble try turn tutorial type under understand unique unit unknown unless
        until unused upcoming update upgrade upload usage user using usual utility valid validate validation value variable variant
        various vendor verify version very video view virtual visible visit visual wait warning watch weather website week welcome
        well what when where whether which while whole widget width window with within without word work worker workflow working
        workspace world would wrap write writing written wrong yesterday your
        """
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
}
