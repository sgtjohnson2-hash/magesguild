using System;
using Vintagestory.API.MathTools;

namespace MagesGuild.Mod;

static class VecX
{
    public static double HorizontalDistanceTo(this Vec3d a, Vec3d b) => Math.Sqrt(a.HorizontalSquareDistanceTo(b));
}
