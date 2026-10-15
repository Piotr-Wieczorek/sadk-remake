namespace Sadk.Convert.Jobs;

/// [stub] Checks that belong to no single file (the settler palette test vector, AM §3.15).
sealed class SelfCheckJob : ConversionJob
{
    public static readonly IJobFactory Factory = new SelfCheckFactory();

    SelfCheckJob(string name) : base("selfcheck:" + name, Array.Empty<string>()) { }

    public override string Kind => "selfcheck";

    public override void Run(ConversionContext ctx) { }

    sealed class SelfCheckFactory : IJobFactory
    {
        public IEnumerable<ConversionJob> Claim(Installation install, ISet<string> unclaimed) => Array.Empty<ConversionJob>();
    }
}
