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
        ["usage-history|1|1|DefaultFolder|normal"] = "71975fbb3562b951c7e32196a05148e16163d347192e4d6607dcee4ce40ed1a9",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "8e39daf45d82068e60b21690349895df110c360bd39696e58bcc06dd1b287742",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "676e643c87b8f3f8db2329b99918ebebeff145e8e477736b904e98d8509e8142",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "7363ca2fbf593fa1fdf05f7af051d4ffa3e074c7a4d26c10013df2f3cf915def",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "bcc0210a3696e22abfd686cf2c3490f0b472ee9a6b1809a04105a7c388390b06",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "d30fc98ceff5de35d7523742b6051387c28a3448140f566365b3ae65f0f71c29",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "5a5cdcd444e6eeaf14f139c52c30976c9908af743666028978bec6b19e473748",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "72d68ee85d479027c93b2b1032dec29c7c698b9aa24028e866dca12a99f8755c",
        ["usage-history|1|1|NetworkFolder|normal"] = "8c61eff6a2f3efbecec8bf2f1e9b2138bb80072a8ddef03e952577e6c06af952",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "ad83ccd91b514447c5870f1b0bb27424867c07a7aacdd7b9f5502dd59c31d00d",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "f2a442be74bdd528aa7f155b37d81f46e125206d350bc9ddf4f9f37667151370",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "3ec6f921d796adf2cc627c6ffd2bd8aed907bbd0d34421d1bf53b20d0ec56483",
        ["agent-names|1|1|DefaultFolder|normal"] = "8ea1833f4525fef4c63b715ea0238d1de46b4d6845d3de1761d87ca81879f1e7",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "51084d9a9c00e1ee97aee1032b12b41322d3eaae3486b8aaab6c3e9f17af34e9",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "00e45c2f05ddd035665f8f324c96820c3f5614f9fe787927170cfb43f53ae17a",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "fc35b3f29e17c238dbeacb0aaca2e050ccce86b2e2d37ebd74c871bf5e37dc6f",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "378e6f2148cad50fcdcaf96589ea466b4d69db55fc55be3e2fad5f2c02002e04",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "73a17aa773e2fd06508dc361d854d18825691f33ce106f32e13fc58cf06e6523",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "d3f8b9425fd058af8f4d42da7ba5f104627dc061506a36328f7dbc38921a1426",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "11ea7629aba152667f6ceaa3c66cb55fe5122dff402848dea588ef314a89e467",
        ["agent-names|1|1|NetworkFolder|normal"] = "c25a73950762028461c12f8137ad9b94ab8d060b0ee8694b0612c6c3f7fafec2",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "6a6750af389665b6f622019722766856630f312fc6fc8c0d4479f747f5da5ab9",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "9459092faf123f0128ea77495c2bfc88d503cebf6ae4f542616f517b73b7a27a",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "f45808cc073163d38881f28876931be7c5cda581c094e3869ec34395c7202dd5",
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
