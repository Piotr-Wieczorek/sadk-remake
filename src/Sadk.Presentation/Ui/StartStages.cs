namespace Sadk.Presentation.Ui;

/// <summary>
/// The start's stages on the loading panel (<see cref="LoadingScreen"/>, from the first frame of a start on
/// a converted installation to the finished main menu): the status text of each and its share of the bar, which stands at a
/// stage's start while the stage works. The weights are the remake's own, the stages' times of a start of the development
/// build measured on the development machine (2026-12-18, the processor uncapped): the installation check 0.65 s, the
/// comparison with the original and the texts 0.28 s, the mods' load 1.26 s, the main menu's mode 0.78 s, then the menu's
/// 3D village 0.94 s, which the panel waits for at the bar's last stage (<see cref="Stage.Hold"/>) before <c>!completed</c> at the full
/// bar.
/// </summary>
public static class StartStages
{
    /// <summary>
    /// A stage of the start.
    /// </summary>
    public enum Stage
    {
        /// <summary>The installation compared with the conversion's record (<c>StartCheck</c>).</summary>
        Check,
        /// <summary>The installation compared with the original (<c>Converter.Reverify</c>), the texts started.</summary>
        Compare,
        /// <summary>The mods found and loaded (their data stage).</summary>
        Mods,
        /// <summary><c>engine.start</c>: the mods' first mode (the main menu) entered.</summary>
        Menu,
        /// <summary>The first mode's view prepares its first picture (<see cref="IPreparingView"/>).</summary>
        Hold,
    }

    /// <summary>
    /// "Checking the installation …"
    /// </summary>
    public const string CheckKey = "!engine.check";

    /// <summary>
    /// "Loading the main menu …"
    /// </summary>
    public const string MenuKey = "!engine.start.menu";

    static readonly float[] Weights = { 0.65f, 0.28f, 1.26f, 0.78f, 0.94f };

    /// <summary>
    /// The status text (a text key) a stage shows.
    /// </summary>
    public static string Status(Stage stage) => stage <= Stage.Compare ? CheckKey : MenuKey;

    /// <summary>
    /// The bar's fraction at the start of a stage: the weights of the stages before it over all.
    /// </summary>
    public static float Fraction(Stage stage)
    {
        float before = 0f, total = 0f;
        for (int i = 0; i < Weights.Length; i++)
        {
            if (i < (int)stage) before += Weights[i];
            total += Weights[i];
        }
        return before / total;
    }
}
