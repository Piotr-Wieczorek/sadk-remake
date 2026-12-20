using Core.Game.Logic;
using Core.Game.Settlers;
using Core.Game.Transport;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

public sealed partial class StreetNetSystem
{
    /// <summary>
    /// <c>NNet::Street::SpawnCarrier</c> S 00668be0: a carrier of the street-carrier good (<c>good_helper</c>,
    /// <see cref="GoodRulesDef.StreetCarrier"/>) created for the street's owner on its middle cell
    /// (<c>NSettlers::System::CreateCarrier</c>), linked to the first slot (<c>StreetLink_LinkCarrierSlot78</c>) and set waiting
    /// for a package (<c>Carrier::StartWaitForPackage</c>), with no walk. Null, and nothing done, without the settlers, the
    /// transport or a street-carrier good. A step of <see cref="PlayerTable.TransferAssets"/>, open for a mod's own transfers.
    /// </summary>
    [ModApi(Since = "0.4")]
    public Carrier? SpawnCarrier(Street street)
    {
        if (World.Registry is not { } registry || !World.TryGetSystem<SettlerSystem>(out var settlers)
            || !World.TryGetSystem<TransportSystem>(out var transport)) return null;
        var good = registry.Entries(BaseKinds.Good).FirstOrDefault(e => GoodRulesDef.Of(e)?.StreetCarrier == true);
        if (good is null || settlers.CreateSettler(street.Owner, street.Mid, good, false) is not Carrier carrier) return null;
        LinkCarrier(street, carrier.Id, 1);
        carrier.SetStateAndStartMovie(transport.MoviesOf(carrier).WaitForPackage, SettlerStates.CarrierWaitForPackage);
        return carrier;
    }
}
