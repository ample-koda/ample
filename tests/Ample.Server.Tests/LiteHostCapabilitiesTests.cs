using Ample.Engine.Hosts;
using Ample.Language;
using Ample.Server.Lite;

namespace Ample.Server.Tests;

/// <summary>Remix's block policy (<see cref="LitePolicy"/>) and the Lite entries of the host matrix (src/Ample.Engine/Hosts) say the same thing.</summary>
public sealed class LiteHostCapabilitiesTests
{
    [Fact]
    public void Every_template_Remix_forbids_is_refused_for_Lite_by_the_matrix_and_no_other()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        List<string> drift = [];
        foreach (TemplateSpec template in spec.Templates.Values)
        {
            bool policy = LitePolicy.IsForbidden(template);
            bool matrix = HostCapabilities.RefusesType(template.Id, spec, AmpleHost.Lite) is not null;
            if (policy != matrix) drift.Add($"{template.Id}: LitePolicy {(policy ? "forbids" : "allows")}, the matrix {(matrix ? "refuses" : "allows")}");
        }

        Assert.Empty(drift);
    }

    [Fact]
    public void Every_forbidden_block_type_is_refused_for_Lite_by_the_matrix()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

        Assert.All(LitePolicy.ForbiddenBlocks, type => Assert.NotNull(HostCapabilities.RefusesType(type, spec, AmpleHost.Lite)));
    }
}
