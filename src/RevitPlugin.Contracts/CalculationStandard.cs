namespace RevitPlugin.Contracts
{
    public enum CalculationStandard
    {
        Russian_SP63,
        Uzbek_SHNK,
        Global_International,
        Uzbek_KMK,
        Global_ACI,
        Global_Eurocode
    }

    public enum EurocodeGeneration
    {
        FirstGeneration,
        SecondGeneration
    }

    public enum AciCodeEdition
    {
        ACI318_19,
        ACI318_25
    }

    /// <summary>Как создаётся раздел армирования: сам плагин, пользователь, или сначала плагин, потом правка.</summary>
    public enum RebarMode
    {
        Auto,
        Manual,
        AutoThenEdit
    }

    /// <summary>Что создавать в Revit.</summary>
    public enum RebarOutputKind
    {
        NativeRebar,
        Family,
        CalculationOnly
    }
}
