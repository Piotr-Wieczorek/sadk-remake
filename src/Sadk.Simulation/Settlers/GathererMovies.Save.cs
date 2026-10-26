using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

public sealed partial class MoveToDeposit
{
    /// <summary>
    /// <c>MoveToDeposit::Store</c> S 00778560: the tag <c>Movie MoveToDeposit</c> v0, int state.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie MoveToDeposit", 0);
        w.Int32(State);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie MoveToDeposit", 0);
        State = r.Int32();
    }
}

public sealed partial class MoveToAnimal
{
    /// <summary>
    /// <c>MoveToAnimal::Store</c> S 007786d0: the tag <c>Movie MoveToAnimal</c> v0, int state.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie MoveToAnimal", 0);
        w.Int32(State);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie MoveToAnimal", 0);
        State = r.Int32();
    }
}

public sealed partial class LookForEmptyPlace
{
    /// <summary>
    /// <c>LookForEmptyPlace::Store</c> S 00777b50: the tag <c>Movie LookForEmptyPlace</c> v0, the result cell. The candidate
    /// list is scratch.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie LookForEmptyPlace", 0);
        w.Cell(Result);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie LookForEmptyPlace", 0);
        Result = r.Cell();
    }
}

public sealed partial class LookForFishing
{
    /// <summary>
    /// <c>LookForFishing::Store</c> S 0077f3b0: the tag <c>Movie LookForFishing</c> v0, the target cell.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie LookForFishing", 0);
        w.Cell(Target);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie LookForFishing", 0);
        Target = r.Cell();
    }
}

public sealed partial class GoMining
{
    /// <summary>
    /// <c>GoMining::Store</c> S 0077d130: the tag <c>Movie GoMining</c> v0, <c>LeaveBuilding</c>, <c>MoveToDeposit</c>,
    /// <c>LookForDeposit</c> and <c>Working</c> (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie GoMining", 0);
        LeaveBuilding.Save(w);
        MoveToDeposit.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie GoMining", 0);
        LeaveBuilding.Load(r);
        MoveToDeposit.Load(r);
        LoadStep(r);
    }
}

public sealed partial class GoAfforest
{
    /// <summary>
    /// <c>GoAfforest::Store</c> S 0077bb70: the tag <c>Movie GoAfforest</c> v0, <c>LookForEmptyPlace</c>,
    /// <c>LeaveBuilding</c>, <c>MoveToDeposit</c>, <c>Working</c> (nothing), the step (the remake's
    /// <c>ReturnToLogicGridAt</c> is a leaf walk and keeps nothing).
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie GoAfforest", 0);
        LookForEmptyPlace.Save(w);
        LeaveBuilding.Save(w);
        MoveToDeposit.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie GoAfforest", 0);
        LookForEmptyPlace.Load(r);
        LeaveBuilding.Load(r);
        MoveToDeposit.Load(r);
        LoadStep(r);
    }
}

public sealed partial class GoFishing
{
    /// <summary>
    /// <c>GoFishing::Store</c> S 0077cdc0: the tag <c>Movie GoFishing</c> v0, <c>LookForFishing</c>, <c>LeaveBuilding</c>,
    /// <c>MoveToPosition</c> and <c>Working</c> (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie GoFishing", 0);
        LookForFishing.Save(w);
        LeaveBuilding.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie GoFishing", 0);
        LookForFishing.Load(r);
        LeaveBuilding.Load(r);
        LoadStep(r);
    }
}

public sealed partial class GoHunting
{
    /// <summary>
    /// <c>GoHunting::Store</c> S 0077cac0: the tag <c>Movie GoHunting</c> v0, <c>LeaveBuilding</c>, <c>MoveToAnimal</c>,
    /// <c>LookForAnimal</c> and <c>Working</c> (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie GoHunting", 0);
        LeaveBuilding.Save(w);
        MoveToAnimal.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie GoHunting", 0);
        LeaveBuilding.Load(r);
        MoveToAnimal.Load(r);
        LoadStep(r);
    }
}

public sealed partial class ReturnToWorkingPlace
{
    /// <summary>
    /// <c>ReturnToWorkingPlace::Store</c> S 0077eee0: the tag <c>Movie ReturnToWorkingPlace</c> v0, its three walks
    /// (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie ReturnToWorkingPlace");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie ReturnToWorkingPlace");
}

public sealed partial class BringGoodToWorkingPlace
{
    /// <summary>
    /// <c>BringGoodToWorkingPlace::Store</c> S 0077f150: the tag <c>Movie BringGoodToWorkingPlace</c> v0,
    /// <c>ReturnToWorkingPlace</c>, <c>PutDownPackage</c>, <c>PickupProduct</c>, the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie BringGoodToWorkingPlace", 0);
        ReturnToWorkingPlace.Save(w);
        PutDownPackage.Save(w);
        PickupProduct.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie BringGoodToWorkingPlace", 0);
        ReturnToWorkingPlace.Load(r);
        PutDownPackage.Load(r);
        PickupProduct.Load(r);
        LoadStep(r);
    }
}

/// <summary>
/// The version-0 layout of <c>BringGoodHome</c> and <c>ReturnHome</c> (S 0077c810, S 0077c100): in place of the plain
/// <c>EnterBuilding</c>, a section <c>Movie EnterBuildingAndRest</c> with <c>EnterBuilding</c>, a <c>Rest</c> and one int;
/// the rest and the int are discarded.
/// </summary>
static class OldEnterBuildingAndRest
{
    public static void Load(SaveReader r, EnterBuilding enter, int version)
    {
        if (version >= 1)
        {
            enter.Load(r);
            return;
        }
        r.Section("Movie EnterBuildingAndRest");
        enter.Load(r);
        r.Section("Movie Construct", 0);
        r.Int32();
        r.Int32();
    }
}

public sealed partial class BringGoodHome
{
    /// <summary>
    /// <c>BringGoodHome::Store</c> S 0077c790: the tag <c>Movie BringGoodHome</c> v1, <c>EnterBuilding</c>,
    /// <c>BringGoodToWorkingPlace</c>, the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie BringGoodHome", 1);
        EnterBuilding.Save(w);
        BringGoodToWorkingPlace.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        int v = r.Section("Movie BringGoodHome", 0, 1);
        OldEnterBuildingAndRest.Load(r, EnterBuilding, v);
        BringGoodToWorkingPlace.Load(r);
        LoadStep(r);
    }
}

public sealed partial class ReturnHome
{
    /// <summary>
    /// <c>ReturnHome::Store</c> S 0077bf20: the tag <c>Movie ReturnHome</c> v1, <c>ReturnToWorkingPlace</c>,
    /// <c>EnterBuilding</c>, the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie ReturnHome", 1);
        ReturnToWorkingPlace.Save(w);
        EnterBuilding.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        int v = r.Section("Movie ReturnHome", 0, 1);
        ReturnToWorkingPlace.Load(r);
        OldEnterBuildingAndRest.Load(r, EnterBuilding, v);
        LoadStep(r);
    }
}
