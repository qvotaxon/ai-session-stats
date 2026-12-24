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
        ["usage-history|1|1|DefaultFolder|normal"] = "2fcad40b16be8b56b73e020383a2cc60ae20df1246b69e80bd1e6d7a9c1df726",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "d6488807162a052866b8d5608bad553e27c52454e4c638a810b177474af41217",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "2ec15dd484e881dcd541865aef0efd6d102207474e03e09335f173a34c7d28e7",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "bbb6dbd2648e38bb11c2bb698e49d9a85e8268ad6978d9cd05810e517c16f9c4",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "94e8f2bba691ad42e9d17603e7f28e7f9c5f4e109b38238166987a5db5b5af90",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "41e4958a1e2b08f8d952784a9daea935eaa4a7e6ee05e50c31c4735b16093f89",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "feb259a38d7b4e659391a53f681e9073a6fc786b88d69d72900dfb542e9b7466",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "ae712323f48b5b0413d57b062e24cb7518912424d8775001f60d731b52a33f43",
        ["usage-history|1|1|NetworkFolder|normal"] = "d67b5fc615a69d7911cfb01769ca9362e53c9d4e49ddb691fb297f70bbe6f5e7",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "83d043f114c9072aa5c44b955e8ef1fae7c79f04fb2d0ea7588b5a0d9d2a8275",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "b6fa32f793395ebbe434370f87e4a13b8a32a881d3f4d0e4dbf1ff849add0a7d",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "4874206822623c7a61577ae32040fed330bea5493e27b930d4d2059ea035a708",
        ["agent-names|1|1|DefaultFolder|normal"] = "81d66bd208e6d9d6ad2d4d61a059029514acf52081f17757df692280160e541a",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "d7412ba6486f02c349fd6bd63b246ef69ea7b1b6219a5dff1cce2ad991b1d9e4",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "76c8fca18096c25e931f18e85382cd48c28fb93ce4e190b4889ab248b4d00a5a",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "ee7d143968f02d143ffad41f7763204f9bdc9a18cd499f4b5f2b140685f873a4",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "fbc70d742d56cb9b3233ee9fa0fcf6a5b63acdeb9df7021c6ea46dacc0550dd6",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "acfd2b66a0009bdba902b454b49a368b7d6d703623321f880c7dbcb407e6abd3",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "094e47561197940ce065c0dd86201cabda2e23970529c193f568733a7ad6b915",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "cc6cad12eba82764883591fb6c5ea6c8175f6f4c167d780fb7b7aa6216da8f5d",
        ["agent-names|1|1|NetworkFolder|normal"] = "7ae4987659db583935571e16b56a15001e06424f0b4460a4f79414a68885d575",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "05253c47d5425d9533835aee1d8dcae35a67ba0f4ef74f5a18be0840ed9153a7",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "440004a22cda40006d7d3af300907c078ec692090fab35c946971300fd703ae5",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "e76ff93e6d2d2c49b19ae899807cf7bcb3f202845b3aba7d0f5c97bd3ef7ad24",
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
