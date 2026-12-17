using System.Runtime.CompilerServices;

// The mark of the supported surface lives at the bottom of the dependency graph, in Sadk.Formats, so that the format
// types the save sections read and write can be marked too. Mods built against an engine whose Sadk.Engine held the
// attribute name it as [Sadk.Engine]Sadk.Engine.ModApiAttribute; the forward sends them to Sadk.Formats, where it keeps
// its name and namespace.
[assembly: TypeForwardedTo(typeof(Sadk.Engine.ModApiAttribute))]
