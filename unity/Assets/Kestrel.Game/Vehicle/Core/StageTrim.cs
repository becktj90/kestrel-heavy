namespace Kestrel.Vehicle
{
    /// <summary>Rings, struts and decals are drawn from one list for the whole rocket. Once a stage has left, its share must go too.</summary>
    public static class StageTrim
    {
        /// <summary>The ring on the joint itself belongs to the stage that left.</summary>
        public const float JointM = 0.05f;

        /// <param name="y">Height of the detail on the rocket, m.</param>
        /// <param name="keptBase">Height of the lowest part still attached, m; 0 before the first separation.</param>
        public static bool Kept(float y, float keptBase) => !(keptBase > 0f) || y > keptBase + JointM;
    }
}
