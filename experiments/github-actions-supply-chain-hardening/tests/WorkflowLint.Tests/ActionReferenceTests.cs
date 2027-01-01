using WorkflowLint.Shared;

namespace WorkflowLint.Tests;

public class ActionReferenceTests
{
    [Theory]
    [InlineData("actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1")]
    [InlineData("actions/aws/ec2@3d3c42e5aac5ba805825da76410c181273ba90b1")]
    [InlineData("octo-org/shared/.github/workflows/build.yml@3d3c42e5aac5ba805825da76410c181273ba90b1")]
    public void A_full_commit_sha_is_pinned(string uses) =>
        Assert.IsType<PinStatus.PinnedToSha>(ActionReference.Classify(uses));

    [Theory]
    [InlineData("actions/checkout@v4")]
    [InlineData("actions/checkout@v4.2.2")]
    [InlineData("actions/checkout@main")]
    [InlineData("actions/checkout@3d3c42e")]
    [InlineData("actions/checkout")]
    [InlineData("docker://alpine:3.20")]
    [InlineData("octo-org/shared/.github/workflows/build.yml@main")]
    public void Tags_branches_short_shas_and_missing_refs_are_unpinned(string uses) =>
        Assert.IsType<PinStatus.Unpinned>(ActionReference.Classify(uses));

    [Fact]
    public void A_local_action_is_fine() =>
        Assert.IsType<PinStatus.Local>(ActionReference.Classify("./.github/actions/setup"));

    [Fact]
    public void A_docker_image_pinned_by_digest_is_fine() =>
        Assert.IsType<PinStatus.DockerDigest>(ActionReference.Classify("docker://alpine@sha256:" + new string('a', 64)));
}
