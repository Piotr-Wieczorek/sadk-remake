using Sadk.Engine.Assets;

namespace Sadk.Convert.Jobs;

/// <summary>
/// <c>.kex</c> → <c>.glb</c> at the same logical path (assets.md §6.1, §6.3, <see cref="ModelImporter"/>): the reader with the client's load-time bake
/// (a file that does not parse to its last byte fails the job: the self-check), KexToModel, GlbWriter.
/// Texture references are resolved as the original resolves them and stored with the material (the <c>SADK_kex</c>
/// extension); the report lists the ones resolved only with the extension swapped to <c>.dds</c>, the ones resolved
/// through a duplicate file name, and the ones not found.
/// </summary>
sealed class ModelJob : ConversionJob
{
    public static readonly IJobFactory Factory = new PerFileFactory(
        p => PerFileFactory.HasExtension(p, ".kex"),
        (install, p) => new ModelJob(p) { Weight = install.Get(p)!.Size });

    ModelJob(string path) : base("model:" + path, new[] { path }) { }

    public override string Kind => "model";

    public override void Run(ConversionContext ctx) => ctx.Import(this, BaseImporters.Model, Sources[0]);
}
