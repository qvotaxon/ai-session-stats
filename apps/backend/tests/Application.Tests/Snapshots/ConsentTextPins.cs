using System.Collections.Generic;

namespace SessionInsights.Application.Tests.Snapshots;

/// <summary>
/// SHA-256 pins over <c>ConsentText.Full</c> for every consent kind, text version, revision, location variant and form (#615).
/// Hash spec: UTF-8 without a byte order mark, lowercase hex, no Unicode normalisation. A pin changes only on purpose.
/// </summary>
internal static class ConsentTextPins
{
    /// <summary>Key: <c>kind|version|revision|variant|form</c>.</summary>
    public static readonly IReadOnlyDictionary<string, string> Text = new Dictionary<string, string>
    {
        ["usage-history|1|1|DefaultFolder|normal"] = "c7d21709639f202b4a84aee744fc5bb415fa91bf6ee7bd9bb14900aa37f64732",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "4e850daa8b3c0dbdd2e74a0db6d740a65df1c77d2837d129959ac7e4018a3b4d",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "4280db7a6817894350e39369ce58e7b832b9510f228210ac8ab927ef5896942e",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "d8978fcb5619421ed158db960c50b54d3329afbaa16ec5e7caa1d9c37f9dc220",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "05feedf144676bb0f2290a351335ec5b8d57dd0b8ec24b335ef43e820ef883ad",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "d4dd950e663dc8fad787ffcc80a564d64a37e167868f8053d9d7a54a2bf00890",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "478fe2cf692b2503110d5d4515740c1d3133dce81fd4f4f0a6b313438872a76a",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "22b2ce1ba67a1ee4f81c525e28482f106b7055feac44f39e8f36fc9bbf669480",
        ["usage-history|1|1|NetworkFolder|normal"] = "d17d2c64b5414782f72493906b8b86ad42bb8cf3bd177d43e3993b2c29373bfd",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "4fa3dff3215c95635ae09521e04625e64d0a7a42daf6b3deec68eab5b2c3fe85",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "62d572e22cd5fd6b3f7dbd25dd94affd22b0b645d07dacd5e89b4c311c4a8fb9",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "344d72cf3cf00da36f999b93459c013b4367659bfd2cbd5711344f554cf365c8",
        ["agent-names|1|1|DefaultFolder|normal"] = "9a1b732c6a66e0a44ed07e77e60529814ced50536d0246235cd5abe0629b928f",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "38e652df4afc1ccbb238fb020887c7e1e1e499382973cdf09db215627833eced",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "310be5f04da3fd7279c59becbd08f0ed1b1fd67a716f0695dc14b464ab9ddea0",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "011b0c130a6dba239b8d00b8248290311bd222f604a679b3eadf80630a37e05e",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "60dbac90cce223b65792ebeb9a0a786dd787ed56cea3d9af3e2ab313f7797cca",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "43910b443fec8fa450f66c6e6898d3a7db9cd7f2be17ac239526947e6961d4ca",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "e1069b803afc22458b6e6b7145440458ee38185a7a3f5c3c1d4cd898d617e453",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "7eb5468c5423b2a75e529905bde8b7a434fb95e460bb350d1938038d959f5f27",
        ["agent-names|1|1|NetworkFolder|normal"] = "943a15b031fcb38b63993748a3e99bfe7e8aea033b7abec1b4a8580d67e11056",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "0c6ce19bb6260ec75e3544fe627c8b7f20343f91fcc93ffba7a143c448169a37",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "af6caa355cdede52b0dcd2bf6fb045cf085c84d85617c417a65bfb8f38cca234",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "5d43559686c1ed5f498ff6691bc12e5514b84cac6f0591beff467e1e1803bcbe",
    };

    /// <summary>Key: <c>kind|version|revision</c>. Value: SHA-256 of the <c>Full</c> string of the own-sessions block of that entry.</summary>
    public static readonly IReadOnlyDictionary<string, string> Blocks = new Dictionary<string, string>
    {
        ["usage-history|1|1"] = "c4b9b626cce729500a9c083a7900661112ba55f2beb4b4d2f0302299c5ca5e51",
    };

    /// <summary>Key: the name of a constant of <c>UsageHistoryMessages</c>. Not consent texts: no version and no release rule.</summary>
    public static readonly IReadOnlyDictionary<string, string> Messages = new Dictionary<string, string>
    {
        ["CannotSwitchOn"] = "ff4569ad746a48187d0f192f7213f37e67d96d2704b1c8d8fd9802266370e42a",
        ["CannotCheck"] = "3e6041048788ef7ba271e25a43f515b746d9ed17a77ca42c12f921b4e43df3ab",
        ["Paused"] = "4a59aaa740fe6f80d784edb101f26fa3b628ee74257ceb7b22be56d421d047d0",
        ["Resume"] = "68cc7fca4b21d7b4d150c1e07ccb5a1506271bb7480083f5b708398a754c6eda",
        ["NotWhilePaused"] = "aec61c8376b621cfd8cb1f095625ee6678f7d7aada16dcc8f5fbf28505a41ffa",
        ["StoredWithoutRecord"] = "444fd1a7b211ea46023fbf8bb32564d222b5822a55d59a82b4ed8dbe75c6e516",
        ["RecordLost"] = "08ec87ce669b7d7d894169b5312eba13f4c9cfc0692cb78029804fc25e9e8ffd",
        ["NamesRecordLost"] = "cd4e2a5554f29f865742054c98b91fe60599e3b36f8d563e574342e84b990d8e",
    };

    /// <summary>
    /// Key: <c>kind|version|revision</c>. Value: SHA-256 of <c>Class|Reason|Confirmation|Released</c> (an absent value is empty). A record pin
    /// changes only on purpose, so that a review sees every change of a class, reason, confirmation or release.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Records = new Dictionary<string, string>
    {
        ["usage-history|1|1"] = "ed7202618b645d9c0689f621ef7bc1e077ec1492b8973b22f43f0fb137126ae9",
        ["agent-names|1|1"] = "ed7202618b645d9c0689f621ef7bc1e077ec1492b8973b22f43f0fb137126ae9",
    };
}
