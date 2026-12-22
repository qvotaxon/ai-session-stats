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
        ["usage-history|1|1|DefaultFolder|normal"] = "68566320fa7baee2cc0fbcff3ce4513eca860eec291c7bc7343626de55cdd8bb",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "d8a2516a2dea97bbb684e24880c211cc93740f46e187a58407b77fad8feabfdd",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "eed5967d209dd45c951d7212b91701d7c2035d9523f8f84d7eaa98e6f1ad6964",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "de593a0cc6a074583730556f2f45def8c3e2dfb654c6b8b823ac8ef2db376173",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "ee9a34cc6f32e165adb6b06363702247f8ae70fe41407688f1422aebc02225fb",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "16e9b3ab2988fe52db6d1988f4344f0a2fda90ffe3bf0c06ee794f9ae75ce6a8",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "3f91d76b012d2974bee1be20b0eb93aa3b557995907af855223e8475fd783376",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "8ce1d6861f21e6f80218d723b1f31c568f268d1952f8bb0796b915a15d6925fb",
        ["usage-history|1|1|NetworkFolder|normal"] = "3f809f15d725eab58123a4ba5372fd17351e8d1156d56be90dba705579064a3c",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "e263c5610f9dc98f5f6414e491be6ac1502c014df2c8b2b0db3c0e5f2366c150",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "080a5f5e72b17013e123bb5237e942d47a6fdaee014417b9b7198376d9c22d9f",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "2467180e85195abecb7b92edbcb02e5d81ecf3dc58a56a0cfe0902ff232d40e6",
        ["agent-names|1|1|DefaultFolder|normal"] = "065fe9b169565397fb042c9289f875c6be68823b82586abbc441c0f74c3e1852",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "603a56ca0545dfb67d8d8c6acf92660147e945152d476e0693a754dfd7be7066",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "e5dd33e2259563e610f638a6bb32193cc478fe444ed5231062a215d0ea667220",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "226eb2eb19f09008dc1d00cf0381b763130b78281f2a505b9bea800db756c535",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "df870479a5eef04251ef46606bedd5e45fed0876a72c07f936934624be2ef6a3",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "bd8f169a8499b400e855a281f5fe2c49f0fbe8d3b75d4d766a723d670ebb4cda",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "069f83a31ca5bbf64bf9ff3616474aaa95c7abf98dacaff2f645367a66401608",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "b01b4e73b90fda848ed249255517a655dc9be065b5bb022682c6e528c8c5a5be",
        ["agent-names|1|1|NetworkFolder|normal"] = "cdb500236274d3f0c45d3734c2af971fc2f37324cd2e03e874d177d9247fcbb0",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "4c13daddcd7e156e0c8f8a59ae4a3ab332968219238e090767902573128bc93d",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "626755ad777e28cffb5779f9e1c9f15dd99e8afbdaa37bf3fb43ead373b4edee",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "3b6da752364f73dc6e59e4afa17c2793c6aea595ed617cc3213c9828a243e73b",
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
