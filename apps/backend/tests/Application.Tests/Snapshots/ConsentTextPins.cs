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
        ["agent-names|1|1|DefaultFolder|normal"] = "78c079033f42beca8da03557b7ff9112946cb116cbf26b5d3212e2290954b399",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "6854dafe45537629fa179087adbc07e11f34740365013d56b6ab34080224ead0",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "2077458472053900a659192a603224b9d8ce90fe3b2ff0e0cf055084494f418e",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "e55d3c63a6b5cdb887c87934504e7dff4a25708e9aa8b8e826f2ee4f9430d83d",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "13281e60d467cd264d3a8fd80c974e5441456888e14f03eadcc72a069965e3c0",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "417cc70757de1ba53d4916d2c14590b4298b0cebf6e816804b8d20708820d132",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "756d0a5fbb6a577caa4854fd7dc8b30b917305cc6e0ac89ea53a325feafdffe8",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "6c26a8c6a7b861fd479128820e6b662457f3ee4ad332e8aba11c39d9655b085d",
        ["agent-names|1|1|NetworkFolder|normal"] = "f6cf495c0f94c6c20604cbe9f8aeff78352e806ff7daa7842d08faa5256fe889",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "c0f2b7a1f618cde57b8dc4c32c202b94c6f8aeb60088f6f2a842086ec5fa3fed",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "1ac02321dc32d795f590d45a7781d41817a1675c157d77aeccd13f07ee4ac4a8",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "733f18bde44aa4a73064c146fba32dc34194cccca9817b7e32bb5eb57cf0c865",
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
        ["HistoryEarlierPermission"] = "f154f0d465adc3bf59957c9ff1d8b3314e9e3437ad2881a17bab6cef6ed0352d",
        ["NamesEarlierPermission"] = "0fd0936a79b88d6a62da4d6563bb648ebbd9f66ea94180f45e5a408ae4689198",
        ["RecordCannotOpen"] = "bdeefbedd04c3e744e30e820d8a358c79857d7fbc0bb873f87dade294d805db2",
        ["RecordNewer"] = "5ee733daf2c265c4eb8b207d17b0fbb41c0a4858ff1e1bbdc428d2763f31e2d5",
        ["RestartNeeded"] = "e0d2ae45fcb21b0a73eb1c4ef364ae7bf9a4498068146c7122afd018fc511a14",
        ["AnswerNotSavedCannotOpen"] = "753f106a2168ba24f69d9fd5a181af3d2eb7aade91cac3a3f90440bc13dff93c",
        ["AnswerNotSavedNewer"] = "1d377a5630516133a1b515542e302562b778b9a139b46c758400b4e8db8f257b",
        ["WithdrawalNotSaved"] = "563d0465504698cc49443ff76a4564f80dd2dcf3be4e43cf2fdb6d39956a5398",
        ["NamesWithdrawalNotSaved"] = "8f51c39c0b8bb62d46b0076cdaa73e4a17274f61f07b0552f620c48b5887bca1",
        ["WithdrawalNotSavedCannotOpen"] = "0cd3945d47eee3a83f3d590300a1c6108e8acfaad4822b8409bf8eae796d1b89",
        ["NamesWithdrawalNotSavedCannotOpen"] = "737699e10b5265e8aaa04a83649d58684cb4c6813bc9c3afa614d0cbdda64dd9",
        ["WithdrawalNotSavedNewer"] = "f50820a1918a0e6d41e361910ff53d8c9b5295e5dd90048254edc72edb753da0",
        ["NamesWithdrawalNotSavedNewer"] = "e3f6c10704a302497919d6dc15261ed927895a4493eaf57ad13222733551c735",
        ["DeletionUnfinished"] = "0af8718afeb3098cfef868523cf60354699127789a35a2217ab120e038b47c93",
        ["DeletionUnknown"] = "1ccb79faf5960401d92b111e59f371a069377c9d8b8237570a9152385f39f3be",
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
