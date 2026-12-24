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
        ["usage-history|1|1|DefaultFolder|normal"] = "50643511248768a6e3537646fe40c322fcb4c87ded735630cf1e6d313d8dfa35",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "58fb9cb248d997076df3ab23e64e881049e19ed839f2b1e4c2775d205b78bd91",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "910cd609ab6e66d1bbbe1116fd4dd8f973b123df2ef0ad7afccf3f62a2becbfd",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "2a32bc1ab7efa67d9efc278003cf1dc5ce200c221575241cafff740b84df6d41",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "d20362d99ec599cceb258f1db68ed1a041036b6de370169ffb4b8f6c7af21f33",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "5ddaf1e4fd4819fd4ef3388083d34c859a031dbbca05ec2b8810771f4176807c",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "c039ab9d120ecbaec3762d23bec22e09bed1c7af3bedf63f6d86ce1191864071",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "fc5cc4a43322fa84d1aa208e72b435d2267fb1964d2067709bb1e974c4a418f4",
        ["usage-history|1|1|NetworkFolder|normal"] = "08da14cf82417faad286746e4dbe1a86e04c22edf5ac28bb300bef76ffa29f1d",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "cee15fecd41f89109de0655423f828bfb45a8b2d95b588f0d39426a80cd24b67",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "4a964a19b19d805e9681c0e77c8c5d9f029fe45c464952eb201109a6000c175b",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "1ce801f2d4c1ced0cf29d0c5fd97bf4214077a282db54c9ea446d61a49058820",
        ["agent-names|1|1|DefaultFolder|normal"] = "f6d2708e4773b2e35c7a9bfca63f2908905148329191dafd78a6c6d087bc5915",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "9f64c032ae90328b176a7fdae533c71d1bcf25e8bd2a9c34aa4cf4590d5d3d2c",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "5a12c5990a36c2e5566801ef3546f5f2af6b15f2940c2add787b87fe13b3a902",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "b11e8e7788b934a63ece2f1b4eb98072ae42ed6d90d49ed79d7e105bb67a3bbb",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "f2030283a01db0ffd21fc195fee857e08db94b01a7ed047d9dac13d2499f9574",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "80bc4132055eb4ab82e5fa6a34a2a793134d524f8fcbbd749d7b6750798f8c5b",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "d7f40bf34c627463fdc64b85568fd3853fc46c00de43377f26cbcaad466d4c77",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "9cb2d407dd5d844b8162a24f1b48780aea1f958f9441e57123e15bdeaeabd138",
        ["agent-names|1|1|NetworkFolder|normal"] = "14c30a9a7d7067c09838ab7c5362c53ea8d4a921d1d5c6cf67500e835e169ca6",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "ef3ba459e98ca5b6ea47258cb65a61c657dbea1ecfc65406b2ca1eb2a225e3f2",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "5a70c13c60f3a5b8781dc5672b5951d697fc15e5c099d7b6d312e23956dcaf2b",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "9f67cb81c2eb55f2627d8502152cfa446904e480baade103ce8142e367560725",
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
