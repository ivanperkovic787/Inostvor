namespace Inostvor.Core.Model.Project;

/// <summary>
/// Namjena konture u rezu (operaterova proizvodna odluka, ne svojstvo geometrije).
/// </summary>
public enum ContourPurpose
{
    /// <summary>Zadano: korisni dio je UNUTAR konture; kerf i lead idu na stranu otpada izvan nje.</summary>
    KeepPiece = 0,

    /// <summary>Vanjska kontura je rub lima (ne reže se); njezine unutarnje konture (rupe, perforacije) režu se normalno.</summary>
    KeepSheet = 1,

    /// <summary>Rez po nominalnoj liniji: bez pomaka za pola kerfa (kerf 0).</summary>
    CutOnLine = 2,
}
