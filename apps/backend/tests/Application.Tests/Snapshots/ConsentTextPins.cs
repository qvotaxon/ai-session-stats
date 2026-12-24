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
        ["usage-history|1|1|DefaultFolder|normal"] = "2a0fc2a44d70ea3ddb086d2c47807589d216b6a42d8e38048cc07b016511437f",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "6c9654e506e72e183ee8bbc5b0250b1067bbe4c6559dea5da135cd980c3a1ed6",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "3510a06b481eed3a2f62be67787e774e8f71bf5676cd48d129876276af3903e5",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "40593f436a9fa4122669ef74cfd18862b9aee02e5d911627b087d871f37487a5",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "6ca9b25f733f38e1970c5ffbc1bb980ed4e90aae8aa4b0cf2994657b1c586ed7",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "68edd059be0fbd68f91ffc739cbd73b2b8a49d6cc40c669a89a1cc178d356857",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "bcd890d7009b7e483b506b687991b71b5d391d086ed6c13cabc1311b6bc1bdb6",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "6fbe3e6e51e461b433abfdb66cce39953494647ee67dffa006c9dea8ca0300d5",
        ["usage-history|1|1|NetworkFolder|normal"] = "f8ea3a34f60235c9a946148a7d24932dba5cbb70d27ff6ecf90e4b0834a86b68",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "c2990272bb78cd1d163abe65926a1568dbebd240881e3efb205b52499be31e1e",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "faf5191261b96f3af52cd7c093dc32a7c309a93e2c72292287a85b04581114f7",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "7b1e714086b7e1d3950ac27e6bcadafb4625482a7612689d52a7d0e5a748969f",
        ["agent-names|1|1|DefaultFolder|normal"] = "12b0ffb37a3ccec1c316d1f2471ee39275be839db2f04612c0908e2f6b638b67",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "707a63d3b0c88718e8a0d86f638c2ff095f30cdcf49baf1a900122f904880b56",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "0c6a3e10884daa708e6d63ee003da4996ec5228f1eefa3cf62d80a65caa69636",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "e8fd48b1a106d43a8b0cee8f8f2c08c7419d6b750f0426ac95f89b410dc7b3e1",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "44a81dd8288035b2e54e96d77a1c4bc344d15a7c6aa8a6704e9b3909448daeaa",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "433f20ac325741ead8e1ce0668b7bd5f86cb310b4476d7a998b92027a11afcae",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "2e1f39417b17a28498d67c36f567f02eec9bbbff4a6845fe5324694f38220369",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "e012dcf171efa0a74a641cb519039d4558d17dc1c7ef67ac4bbc64b8e15f2814",
        ["agent-names|1|1|NetworkFolder|normal"] = "1ca7914f03e45b9821a01aa07f25b68e218c39237cefe1908c636c7e0d246968",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "8dbffcd2860af3df983a05e0423134befb48a6798332fb51ba5923fb25863dc4",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "abe1bcc5622b0920182431aecf278abf957be01ada0eb08ba119d05def94ce6b",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "c812a3e9013c36fcc550811d2cd17b2f26a7485fb39bc0ca0e72fd16be13b8a2",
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
