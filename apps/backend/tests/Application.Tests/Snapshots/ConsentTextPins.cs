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
        ["usage-history|1|1|DefaultFolder|normal"] = "f83bce7972116ee5fbb1b3afcf72be515d9642b2c229ccdae215cddc4b45b609",
        ["usage-history|1|1|DefaultFolder|stored-data"] = "75d865dd6e8d72b252d8927698580b6de2db96a682a08492d2574d691194c0e0",
        ["usage-history|1|1|ConfiguredFolder|normal"] = "11343a62e15c5f3b0ee2ce2a4b97d7f96e67014691d162da0f0ff940ca1fd1cf",
        ["usage-history|1|1|ConfiguredFolder|stored-data"] = "660e4ff4aef9f29fb14bb1a6f6dfd2f35a4ad640695d723b81aa33a5a2feffc9",
        ["usage-history|1|1|SynchronisedFolder|normal"] = "38173af95fd0b26d4d9b1eb7590fc1c7b3e89b3c822fcbc11ec60cb0f7692156",
        ["usage-history|1|1|SynchronisedFolder|stored-data"] = "68a4d093885ca2b379d8ca64f87e6277a2dae00794e20a7b4a8c720482d72917",
        ["usage-history|1|1|SynchronisedDefaultFolder|normal"] = "b4690989dc1b7c62f1384bda421e8ee9a44e9dd2d7b91ca744ed17efbb009202",
        ["usage-history|1|1|SynchronisedDefaultFolder|stored-data"] = "bacb4429801e34690d18e5f70d6af16f7be979318d663080a96a6d39e8be5604",
        ["usage-history|1|1|NetworkFolder|normal"] = "57ba8789fd003937fbffc8ae5ed056f7b320ee10c08b9640abc65e8bc68c04c3",
        ["usage-history|1|1|NetworkFolder|stored-data"] = "ecb318617aa233bb30f3d210c426e83087eb7ebaafed7779dda56d868c0e56af",
        ["usage-history|1|1|NetworkDefaultFolder|normal"] = "b5b82474166df6c88ee5f026c3a5a7ca01d8f66e2bb166e4286ee29698edeffa",
        ["usage-history|1|1|NetworkDefaultFolder|stored-data"] = "88a7349995f297d49b573cbd06e6e916a272db8e29c8200320dc22e65540a5c8",
        ["agent-names|1|1|DefaultFolder|normal"] = "398b09ec3eae1c24b85f376bc2643186822d932654ed4003dd4bcfe4bc6a9ef6",
        ["agent-names|1|1|DefaultFolder|stored-data"] = "7c785ad274690d3387988df963c239415aed8ce093d6a1e634f275387eb21aa2",
        ["agent-names|1|1|ConfiguredFolder|normal"] = "ef34eaccc7c42ad9a347cfbea94fb14816305d3384fdd27e474ee7b3aba67df5",
        ["agent-names|1|1|ConfiguredFolder|stored-data"] = "0891586d65fa1efac7bc6bc8e2b1deb200e461b25104ed1e18846f180780daa4",
        ["agent-names|1|1|SynchronisedFolder|normal"] = "9b7b73c6b55f70fcf0e544d818495f8556f5140a1db643ec535c6c8a14d142db",
        ["agent-names|1|1|SynchronisedFolder|stored-data"] = "1eb8e5c1e357b158af6670c7d3bf80c7ae37463d72dc04e8e108e819867f63d3",
        ["agent-names|1|1|SynchronisedDefaultFolder|normal"] = "aefe1e729083ec0b6ee6e9ac7cfeb211166e64826748d74b59a8bfca49a0db1d",
        ["agent-names|1|1|SynchronisedDefaultFolder|stored-data"] = "32ca13e1a26d64b1c7714831a52f57d0bfc0b90ec0d4e7f0c56be64b1b0ace8b",
        ["agent-names|1|1|NetworkFolder|normal"] = "26a39d962a6e3aa4a42b058b8fbb10fa4fb923e2fcf6d209223c3e59d164d47b",
        ["agent-names|1|1|NetworkFolder|stored-data"] = "68e61cbb3654d1720217afb59d076d81d463310aab871d97d506b2628c2292e4",
        ["agent-names|1|1|NetworkDefaultFolder|normal"] = "05cb2474114ab36e3db1fd1ab4e9098a9f1508fdbedff3f02b429cea9ef8f2fd",
        ["agent-names|1|1|NetworkDefaultFolder|stored-data"] = "1f824c089a52556383822e2338530064587e8ac961db425332b863513d9f9435",
    };

    /// <summary>Key: <c>kind|version|revision</c>. Value: SHA-256 of the <c>Full</c> string of the own-sessions block of that entry.</summary>
    public static readonly IReadOnlyDictionary<string, string> Blocks = new Dictionary<string, string>
    {
        ["usage-history|1|1"] = "a85a31fe299d8b5df31f908be540e0e1dfe7daa8a639190701d21d6cf359cdbf",
    };

    /// <summary>Key: the name of a constant of <c>UsageHistoryMessages</c>. Not consent texts: no version and no release rule.</summary>
    public static readonly IReadOnlyDictionary<string, string> Messages = new Dictionary<string, string>
    {
        ["CannotSwitchOn"] = "ff4569ad746a48187d0f192f7213f37e67d96d2704b1c8d8fd9802266370e42a",
        ["CannotCheck"] = "94e6f11c9cf57596dd6d3858625b62d804be0e59d45d7dd06fd1a1afebe82c6b",
        ["Paused"] = "4a59aaa740fe6f80d784edb101f26fa3b628ee74257ceb7b22be56d421d047d0",
        ["Resume"] = "68cc7fca4b21d7b4d150c1e07ccb5a1506271bb7480083f5b708398a754c6eda",
        ["NotWhilePaused"] = "aec61c8376b621cfd8cb1f095625ee6678f7d7aada16dcc8f5fbf28505a41ffa",
        ["StoredWithoutRecord"] = "444fd1a7b211ea46023fbf8bb32564d222b5822a55d59a82b4ed8dbe75c6e516",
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
