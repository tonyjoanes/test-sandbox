using System.Text.RegularExpressions;

namespace WorkflowLint.Shared;

/// <summary>How a 'uses:' value is pinned.</summary>
public abstract record PinStatus
{
    private PinStatus()
    {
    }

    /// <summary>A local action in the same repository (./path). It moves with the commit being built.</summary>
    public sealed record Local() : PinStatus;

    /// <summary>A container image pinned by digest (docker://image@sha256:...).</summary>
    public sealed record DockerDigest() : PinStatus;

    /// <summary>Pinned to a full 40-character commit SHA.</summary>
    public sealed record PinnedToSha() : PinStatus;

    /// <summary>Anything that can move under you: a tag, a branch, a short SHA or no ref at all.</summary>
    public sealed record Unpinned(string Reason) : PinStatus;
}

public static partial class ActionReference
{
    public static PinStatus Classify(string uses)
    {
        var value = uses.Trim();

        if (value.StartsWith("./", StringComparison.Ordinal))
        {
            return new PinStatus.Local();
        }

        if (value.StartsWith("docker://", StringComparison.Ordinal))
        {
            return DockerDigestPattern().IsMatch(value)
                ? new PinStatus.DockerDigest()
                : new PinStatus.Unpinned("the container image is referenced by tag, not by an @sha256: digest");
        }

        var at = value.LastIndexOf('@');
        if (at < 0)
        {
            return new PinStatus.Unpinned("it has no ref at all, so it follows the default branch");
        }

        var reference = value[(at + 1)..];
        return reference switch
        {
            _ when FullShaPattern().IsMatch(reference) => new PinStatus.PinnedToSha(),
            _ when ShortShaPattern().IsMatch(reference) => new PinStatus.Unpinned($"'{reference}' is a short SHA, which is ambiguous and can be spoofed"),
            _ => new PinStatus.Unpinned($"'{reference}' is a tag or branch, which the action's owner (or anyone who steals their token) can move"),
        };
    }

    /// <summary>The fix to suggest for an unpinned reference.</summary>
    public static string HowToPin(string uses) =>
        uses.Trim().StartsWith("docker://", StringComparison.Ordinal)
            ? "Pin the image to an @sha256: digest."
            : "Pin it to a full 40-character commit SHA and keep the version as a comment.";

    [GeneratedRegex("^[0-9a-fA-F]{40}$")]
    private static partial Regex FullShaPattern();

    [GeneratedRegex("^[0-9a-fA-F]{7,39}$")]
    private static partial Regex ShortShaPattern();

    [GeneratedRegex("@sha256:[0-9a-fA-F]{64}$")]
    private static partial Regex DockerDigestPattern();
}
