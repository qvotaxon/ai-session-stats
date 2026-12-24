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
        ["usage-history|1|1|DefaultFolder|normal"] = "557df792f92d4bd496fd3e3ef0d28d721c4eb5d853157c6e6f6a25a4e65409f4",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "243848f998b0a41ca8a292a5d78da485d2d75286616f6b86458edf85d4dcc533",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "aeebbd422c3fa897723f66fecf453659b6a762afe84fac414a66a12583aa82c8",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "9adcdce5add8ed4c1ad13e42f064fcb8ea3002f291c29121e3acc227a6e83314",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "c7b2519c99bb45186780b192810ef717cc542c118c62e481b88085fb449bcf97",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "ec38ab2a905e71a1213eefb74772e828c0654d448e771cfb2de7fb6cecc47e90",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "95cb3ad9dbef67c589b92c4c3d3ce07e2212f58c33f9aa74ae1b2666b869bd50",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "7c5563fa47cd5def985c74efc2911fadb683f80476e983ddbc736847b7e5b471",
        ["usage-history|1|1|NetworkFolder|normal"] = "574778da4a2aec7b81f672a7c1b9e9e95df0bb1ceddd5522dfdd4a5dde6998c5",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "9b90197950b8cc82f0f46695a9772a312015e0b363a38a9a96f6f123eaf2cae5",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "10308eadb5ecf9268c7db48a7053cc18b5a55b16401c31f007c4aa4af2783e4f",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "40b4ceefa0e4801c5510f0b847b732b63ac686ae216036cbcb276c537317fae9",
        ["agent-names|1|1|DefaultFolder|normal"] = "cfc8d8ddd7a563476390f62ebf83b3538adf6156ff6e106f02b04a482a8a0590",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "432d3988bf15b8849a59d40d978a70e928ab188f8449c1e38a452f49705516af",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "e77732b7b79f3f14cdeb6b0a26a36ef7ed5cb81894d3b9deb0a4621efbc8c2dd",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "f5b56200c4d3f33c4ce790bd153fd2b31d70721f41cb4155dc1a24383347841c",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "5a649f4b13d4c5be8fd4f493afea1c349a908ac4b813ab537ecd6eea34a63b27",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "e2662a6dfb86f1089fbf636fde677cd21d5e2fe0f1aa801ae95bc8c13e639730",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "dbdb531a3467c5b7ccaba81b0a923ac1680940f0d72fa873bac37e415ee68f55",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "1712cd1714f047295f777419ca36361415c2caa33533324d067c8de6d032f9ea",
        ["agent-names|1|1|NetworkFolder|normal"] = "7a31b50fa77a2ae8738dc8509ad9ccca9c6dbdd565e41dd9ca7ff883d7ae00d2",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "218da80dc680aeed485e8ffda6207a7d19731692112488534bad0f7a76c025d8",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "f94ee0485f7ca5391416a232be134d7098938c33d6be1a79131586557206ac2f",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "eb7fc43ea8e29459fb4c65aa0031499cece0ae0dffa01a30040555644a452cfb",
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
