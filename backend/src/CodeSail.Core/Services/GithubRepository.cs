using System.Text.RegularExpressions;

namespace CodeSail.Core.Services;

public static partial class GithubRepository
{
    public static bool IsValid(string url) => RepositoryUrl().IsMatch(url);

    [GeneratedRegex(@"\Ahttps://github\.com/[a-z0-9][a-z0-9-]{0,38}/(?!\.{1,2}/?\z)[a-z0-9_.-]{1,100}/?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RepositoryUrl();
}
