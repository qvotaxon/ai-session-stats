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
        ["usage-history|1|1|DefaultFolder|normal"] = "a9c0232ebf4db43380f455a7e471e0ed9f1451a990a48ff600b34588a2b00c89",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "a5adc7c0413bcff3809aa109fc1ac562cca562a7aa240c54a0bf7d25629b160b",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "5a3914cfaf836da48f8b34d7c89a3cbdd017dc523ce0078cc6309938b66e4a06",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "104ca116550bb09435d01256f65e20ddb641a45af95a18a9e37f27e8c9a1ad21",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "e9327694a4aa496cfc8b3007ac4c6e9cf03f5c09057546350e18e0f04b5314fd",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "8c2e112f879e205a5173e3a1f1510afa04fd9bdb36b46d1b50c6a08b9114558e",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "594d5bb31958e95452ec5d3afd3d05a1bd5d1e02c711be178026758316069acd",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "f4a85ea218c31e6e4fbb4d6d4d0f3847f180acd7527c8b1cab3563aa1487fd6b",
        ["usage-history|1|1|NetworkFolder|normal"] = "a58cb206484e3bffdc8cb4195dc60bca7d4de11cee3dc6dc9a0481e87c450e62",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "83d4e76e3d27e4ba2cd858fe3f3ba824cdb808adea5dd611761cf7b465558d11",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "45d163a53c420a45c06e785c8c69b104c1d98e1a9ae51e0ffd59f34db878587c",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "5286b6264725da296a2e4233fa6554ac0999da7d2c52e499806e93b7a331ebee",
        ["agent-names|1|1|DefaultFolder|normal"] = "6e0748b0f050d061df570a3b5d5e988dcea2f121cc3da0852aae625e256c9a6c",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "6b3144f66a42c266c4f486360258350c4584ceb0737ce1f6f4eb87ee4d37385c",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "667b65c92fa16e5b8ab39d4b6993f44aefaae166ab8595cddd69581a2fe69a37",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "5308b0032988b16ce6c74d15781e3ce51008484b6ec5fc77ee9a04efb3fcb7e5",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "b9291b2dd0f0252b67d94c261aca91c80d26578dca30330475728a4cefb91450",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "6ce202a55e270ed99e6f07a2be5c103e870ba1054327b1971808babc1b18ab12",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "f426d6f5ff461869f33c7e7c65d6398e226d0cee7f263ba31dd93d058f0a064c",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "8affd11fe4d3e675543ce4ee1bc0340fa18c4af779b64883b1f185b86aa340ae",
        ["agent-names|1|1|NetworkFolder|normal"] = "f774c1af48a7544abbfde9d8e3823cc29498b5359a752d44a2c6abae2392df72",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "81c7940c957c47d6d852de438485da1c2b5e4f9cce9ea98bbf09fcf3f345fa65",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "e4310f03886fe56b0e76ef0272cb099cdc9e8e0ef75f6f599cd3b97360b6a827",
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
        ["usage-history|1|1"] = "102a18e30a799c9f87a172b7a3dc5e0f87bde3e1d2fd623074fd3e01f03dc43a",
        ["agent-names|1|1"] = "102a18e30a799c9f87a172b7a3dc5e0f87bde3e1d2fd623074fd3e01f03dc43a",
    };
}
