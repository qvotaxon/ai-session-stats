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
        ["usage-history|1|1|DefaultFolder|normal"] = "b158a1f4a718dc25a9023d70360efc8e62f7adc546f58d904a0a4b0cf1c3f39d",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "7237e7a6e852f77d55582bf479f8861f570766708624dd23b68507d792c213b9",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "3b64219deb87f40fade5c911ef8a77335f09fec5f7b9e2d8838c1e0f873713a6",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "d96f06c4a8f6234b704e08b71d5e8c73ad60c881a99bcc5e6771534fefec133c",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "711a84210eb97506cce553ba6e0d9664ff6f19628af508a69dae505b158f4bb7",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "5fd42504434dd1e0560ec6bdc62bfacea536e3c6e8d8be33b53917c5c019bec6",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "f5484832188e7704b488f1ed4d2f89bf8f8a67d5e963b5539d5b27672981fd20",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "7b3a5e8f3f5ec99b5b6ce2160d6b7fff7e0cf999eb6b235b907b355ea5b62bbb",
        ["usage-history|1|1|NetworkFolder|normal"] = "ca7711965e98969f3e668c5951eb723c88dc1d562e46c8f171190fb7f26da1a2",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "26a9c67849725d0c5912cf3cefb71efb3ea3af77e5b939823093a587a00e9fa3",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "b8e3ed826012914e0b15db583cc23cb1148373ef0b30be1b93b5ed1456e7740e",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "4468a8ef5a1a30aa4fd04688a6f02caaa6358b93ce758ce0cdc46eb2a2d16c8b",
        ["agent-names|1|1|DefaultFolder|normal"] = "ad23f3ae45a766573d41371a16c2c26ad2a7d3b30d753dffcae138eddf19cb16",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "4f3bf01259207e5d6fc00749e02759d06f5eade0b16f429f141c104ffa9bc0ba",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "778e17048ef66e439df21f9810dda3bd767af783a1b506332be8aced07a25dfd",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "21cd3f978f58c7299b8fbe398deff52c323d80fa7787cdf7f6b0fa4d758e5a69",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "bd45b59f21ae6c69e6e33477c3a9cc67723fb53227356d1666ceb25532afabfb",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "72921a74025f6ba956d343c176fcd1ba598099b56af6ca0aa4adf87545f509c8",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "b87373684da328a449a8e363e953ed29417e557b947df76445004fba6cde5922",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "175f47f5fb8c9c6b6e390e55c957d5c3c423d8b13d5f187b97f673766292a6d6",
        ["agent-names|1|1|NetworkFolder|normal"] = "2552de3ec634d307ae6dada0fa785d347e287b203caa7a5b624f851b9fb37f8b",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "5ae1837ee73bfd42bbd050dfcba6ad8f2400e28e308cd5a3166fff4fe8bc6719",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "fb3620562cc6dd85e1ba5d08e2dce961f9052783f2aa2543a80ffc696d44bae0",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "39b01510768e48dc02199e213a234104c7492824ee117cacb35e326dd452d4e5",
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
