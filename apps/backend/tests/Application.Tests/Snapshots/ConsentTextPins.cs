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
        ["usage-history|1|1|DefaultFolder|normal"] = "a103eb0594d9c4fc3891dbe4438159122277c97208cfba7630eb1dc2332b3174",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "3ed11cb429464ba4942c2f2f22cd7c0f5daa8504814d1bc480c06f49ac104a7b",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "eafd18ff2ede1071c456b428d02544b016e4105d0f9458048fade090112a6227",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "538435de64a528fd8684d8934ff730479b6e91b8af930ebd88c9291a741bbdf7",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "38ad2e85849818ac4699d40a686e58badd27f25a003f42df2489a18c002adc1c",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "7c5f0c374db45e16665d5e7399b76547ac6d72f4c82d9b3fe31e8795ba71ee95",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "b5439bcc33e46cd6c3ceaa5b45f329a71848e91b9820a4a996d0d2a894153368",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "9c959b2a6e47dba36045c8911b58cb353d8fd3916943a00243c7e49f85702ddc",
        ["usage-history|1|1|NetworkFolder|normal"] = "247e72a6c236c2b8bebb589b649c0cd6c05aadc0b35ed9e850752beec076dcb2",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "1f5ff0e5d229e3b2ac724f603c1180b8c1ace7b694599989a0d37f146a114876",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "7a31a3933097d9be6e14bfabe12d5891b12811a56a3ca1d2b965a3b6007baeb2",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "d80cdf3e8e15ee19cd0f65659b7d307202dfbd6f3365d81cb05ee3c378736557",
        ["agent-names|1|1|DefaultFolder|normal"] = "01914299dd615cb45cd76797379706004560d26c9275268db929ae14676e274d",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "6b3144f66a42c266c4f486360258350c4584ceb0737ce1f6f4eb87ee4d37385c",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "ddd07eff0ac414ef295cd9015788b5c55af2740589eff7aa018610390864da14",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "5308b0032988b16ce6c74d15781e3ce51008484b6ec5fc77ee9a04efb3fcb7e5",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "9ff6df391f9dc4e1edc171bf4fa61a8e345653ed0cf140534060f988761a9768",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "6ce202a55e270ed99e6f07a2be5c103e870ba1054327b1971808babc1b18ab12",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "562033cdd7a857dc7bb9edf9528d8d1da60090514f7283b0b6650851e82ad052",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "8affd11fe4d3e675543ce4ee1bc0340fa18c4af779b64883b1f185b86aa340ae",
        ["agent-names|1|1|NetworkFolder|normal"] = "524254d659c8a4030fc0f708f779736fc0b2dc28bc59d85f4e332ee51949832b",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "81c7940c957c47d6d852de438485da1c2b5e4f9cce9ea98bbf09fcf3f345fa65",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "ec821a68cdc848d19e360f93b154bd3cb3ddc35900106b9e34a086d1f2b55c70",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "a6da34efc3b6d452b353083662b85aebaabba2b8dfc35c152d50fb259eb9e097",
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
        ["NamesRecordLost"] = "79168a2c686a82ca6f3b7d847631111c0976679cc73237126c86f81e52f6d95a",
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
