using System;

namespace CardBase.Scripts;

// Preserve the original random sources unless an isolated test supplied a seed.
internal static class GameplayRandom
{
#if TOOLS
    internal static Random Episode { get; set; }
    internal static Random Shared => Episode ?? Random.Shared;
    internal static Random Create() => Episode ?? new Random();
#else
    internal static Random Shared => Random.Shared;
    internal static Random Create() => new();
#endif
}
