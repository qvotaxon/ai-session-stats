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
        ["usage-history|1|1|DefaultFolder|normal"] = "eccfbe02731eec7ad9fe934454b8d35e0c51db47be11f18a4b15e3c9eca481f3",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "f69f4bfc5b03f8fa77238d546fa58dc1aaaa749c5056d36e8d0802f1a1e08092",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "f6911aae754ba72ee0e3a5db94b39c346e4f3983dd9daa397bcfd68f50cc9f16",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "1eabc3f433380f7c30cf395853ee343ea0a6568f4a276340ea62468a3bb82127",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "6be49a3301d78ccc05a826b48052b93ebd69c00128a48c5457f1c40df057b688",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "c2d21de946db5c3bdf45fd0b8549174d97ff4b37043710ca71a14a269c284831",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "225609b563f9090b7bd07bbdd6a2ceb90f9cdac48e756f04f4e5a80582c3c4a0",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "f10e3c7f667a66a38fefcf45fdd80c0064fbf152046f940db9218d265df5a845",
        ["usage-history|1|1|NetworkFolder|normal"] = "685e3f011323835533ee88aefabfbccf3783e460b1a61bd1d350530c966919fa",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "beb874e410234ce8af926a7c65e0037da018dc950fe4ec884043dd35247cc720",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "ccf95dfd16ed0872484cb365d41972f7b3f7c326e94278bf537c0a6f3b1e3319",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "545861dca5069438f665fd6acf3ca7e898fa276c7fb63e35cace382d3c3ee89c",
        ["agent-names|1|1|DefaultFolder|normal"] = "398b09ec3eae1c24b85f376bc2643186822d932654ed4003dd4bcfe4bc6a9ef6",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "7c785ad274690d3387988df963c239415aed8ce093d6a1e634f275387eb21aa2",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "ef34eaccc7c42ad9a347cfbea94fb14816305d3384fdd27e474ee7b3aba67df5",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "0891586d65fa1efac7bc6bc8e2b1deb200e461b25104ed1e18846f180780daa4",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "9b7b73c6b55f70fcf0e544d818495f8556f5140a1db643ec535c6c8a14d142db",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "1eb8e5c1e357b158af6670c7d3bf80c7ae37463d72dc04e8e108e819867f63d3",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "aefe1e729083ec0b6ee6e9ac7cfeb211166e64826748d74b59a8bfca49a0db1d",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "32ca13e1a26d64b1c7714831a52f57d0bfc0b90ec0d4e7f0c56be64b1b0ace8b",
        ["agent-names|1|1|NetworkFolder|normal"] = "26a39d962a6e3aa4a42b058b8fbb10fa4fb923e2fcf6d209223c3e59d164d47b",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "68e61cbb3654d1720217afb59d076d81d463310aab871d97d506b2628c2292e4",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "05cb2474114ab36e3db1fd1ab4e9098a9f1508fdbedff3f02b429cea9ef8f2fd",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "1f824c089a52556383822e2338530064587e8ac961db425332b863513d9f9435",
    };

    /// <summary>Key: <c>kind|version|revision</c>. Value: SHA-256 of the <c>Full</c> string of the own-sessions block of that entry.</summary>
    public static readonly IReadOnlyDictionary<string, string> Blocks = new Dictionary<string, string>
    {
        ["usage-history|1|1"] = "079c8663e043a3d600802a09fe5b65058f84280fe73ab3ec0304a12351c83c78",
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
