using System.Globalization;
using System.Text;
using Inostvor.Core.Model.Machines;
using Inostvor.Core.Model.Toolpath;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Post.Tests.SheetCamRepro;

/// <summary>
/// EKSPERIMENT (nije proizvodni kod). Emulacija SheetCAM-ove Lua post API-je, toliko koliko treba da se
/// pet stvarnih <c>.scpost</c> datoteka reproducira nad ISTIM ulazom.
///
/// <para><b>Zašto ne kroz <c>GCodePostBase</c>:</b> naš emitter ima vlastito zaglavlje, vlastite
/// komentare po sekvenci i vlastiti pojam sekvence probijanja. Kad bi bazna linija išla kroz njega, diff
/// bi mjerio NAŠE dizajnerske odluke umjesto razlika među SheetCAM postovima. Zato je ovo neovisan,
/// namjerno tanak harness.</para>
///
/// <para><b>PRETPOSTAVKA KOJU TREBA ZNATI:</b> Lua post definira ŠTO se emitira kad SheetCAM pozove
/// <c>OnRapid</c>/<c>OnPenDown</c>/<c>OnMove</c>, ali NE i koje pozive SheetCAM izdaje ni kojim redom.
/// Taj je redoslijed ovdje pretpostavljen (vidi <see cref="SheetCamPost.Run"/>) i identičan je za svih
/// pet postova. Posljedica: izlazi su usporedivi MEĐUSOBNO, ali se NE SMIJU uspoređivati sa stvarnim
/// SheetCAM izlazom.</para>
/// </summary>
internal sealed class PostWriter
{
    private readonly StringBuilder _out = new();
    private readonly StringBuilder _line = new();
    private readonly Dictionary<string, string> _modal = new(StringComparer.Ordinal);

    /// <summary>Doslovni tekst; <c>\n</c> zatvara redak kao i u Lui.</summary>
    public void Text(params string[] parts)
    {
        foreach (var p in parts)
        {
            foreach (var ch in p)
            {
                if (ch == '\n')
                {
                    Flush();
                }
                else
                {
                    _line.Append(ch);
                }
            }
        }
    }

    /// <summary>Emitira samo ako se razlikuje od zadnje emitirane vrijednosti (Lua <c>post.ModalText</c>).</summary>
    public void ModalText(string text)
    {
        if (_modal.TryGetValue("__text", out var last) && string.Equals(last, text, StringComparison.Ordinal))
        {
            return;
        }

        _modal["__text"] = text;
        _line.Append(text);
    }

    /// <summary>Emitira riječ samo ako se vrijednost promijenila (Lua <c>post.ModalNumber</c>).</summary>
    public void ModalNumber(string word, double value, string format)
    {
        var text = Format(value, format);
        if (_modal.TryGetValue(word, out var last) && string.Equals(last, text, StringComparison.Ordinal))
        {
            return;
        }

        _modal[word] = text;
        _line.Append(word).Append(text);
    }

    /// <summary>Uvijek emitira, ali osvježava modalno stanje (Lua <c>post.NonModalNumber</c>).</summary>
    public void NonModalNumber(string word, double value, string format)
    {
        var text = Format(value, format);
        _modal[word] = text;
        _line.Append(word).Append(text);
    }

    public void Number(double value, string format) => _line.Append(Format(value, format));

    public void Eol() => Flush();

    /// <summary>Zaboravlja modalno stanje — koristi se kad post promijeni os ili offset.</summary>
    public void ResetModal() => _modal.Clear();

    private void Flush()
    {
        _out.Append(_line.ToString().TrimEnd()).Append('\n');
        _line.Clear();
    }

    public override string ToString()
    {
        if (_line.Length > 0)
        {
            Flush();
        }

        return _out.ToString();
    }

    /// <summary>Lua formati: <c>0.0000</c> = fiksne decimale, <c>0.###</c> = odbaci nule.</summary>
    private static string Format(double value, string format)
    {
        var net = format.Replace('#', '#');
        return value.ToString(net, CultureInfo.InvariantCulture);
    }
}

/// <summary>Ulaz eksperimenta: isti za svih pet postova.</summary>
internal sealed record SheetCamInput
{
    public required ToolpathProgram Program { get; init; }

    public required MachineProfile Machine { get; init; }

    public double SafeZ => Machine.SafeZ;

    public double PierceHeight => Program.Technology.PierceHeight;

    public double CutHeight => Program.Technology.CutHeight;

    public double PierceDelay => Program.Technology.PierceTime;

    public double FeedRate => Program.Technology.FeedRate;

    /// <summary>
    /// SheetCAM ima predgrijavanje kao svojstvo alata, a mi ga u modelu nemamo. Zadano 0 (plazma bez
    /// preheata); ostaje podesivo jer je grana <c>if (preheat &gt; 0)</c> prisutna u svim postovima i
    /// eksperiment bi je mogao htjeti pobuditi.
    /// </summary>
    public double Preheat { get; init; }

    /// <summary>Odgoda nakon gašenja baklje; isti razlog kao <see cref="Preheat"/>.</summary>
    public double EndDelay { get; init; }
}

/// <summary>Zajednički kostur: stanje koje Lua post vidi kao globalne varijable + driver.</summary>
internal abstract class SheetCamPost
{
    protected PostWriter Post { get; } = new();

    protected double CurrentX { get; private set; }

    protected double CurrentY { get; private set; }

    protected double CurrentZ { get; private set; }

    protected double EndX { get; set; }

    protected double EndY { get; set; }

    protected double EndZ { get; set; }

    protected double ArcCentreX { get; set; }

    protected double ArcCentreY { get; set; }

    protected double ArcAngle { get; set; }

    protected SheetCamInput In { get; private set; } = null!;

    /// <summary>Naziv izvorne SheetCAM datoteke — ide u izvještaj, ne u G-kod.</summary>
    public abstract string SourceFile { get; }

    /// <summary>Značajke koje ovaj post ima, a INOSTVOR ih danas ne može reproducirati.</summary>
    public virtual IReadOnlyList<string> KnownGaps => [];

    /// <summary>
    /// PRETPOSTAVLJENI SheetCAM driver — identičan za svih pet. Po sekvenci:
    /// rapid na sigurnu visinu → rapid na točku proboda → rapid na visinu proboda → <c>OnPenDown</c> →
    /// rezni pomaci na visini reza → <c>OnPenUp</c>. Na kraju <c>OnFinish</c>.
    /// </summary>
    public string Run(SheetCamInput input)
    {
        In = input;
        OnInit();
        OnToolChange();

        foreach (var sequence in input.Program.Sequences)
        {
            OnNewOperation(FormattableString.Invariant($"Kontura {sequence.SourceContourId}"));

            Rapid(sequence.PiercePoint.X, sequence.PiercePoint.Y, input.SafeZ);
            Rapid(sequence.PiercePoint.X, sequence.PiercePoint.Y, input.PierceHeight);
            OnPenDown();

            foreach (var move in sequence.Moves)
            {
                EmitMove(move, input.CutHeight);
            }

            OnPenUp();
        }

        OnFinish();
        return Post.ToString();
    }

    private void Rapid(double x, double y, double z)
    {
        EndX = x;
        EndY = y;
        EndZ = z;
        OnRapid();
        Commit();
    }

    private void EmitMove(CutMove move, double cutHeight)
    {
        switch (move.Geometry)
        {
            case LineSeg line:
                EndX = line.EndPoint.X;
                EndY = line.EndPoint.Y;
                EndZ = cutHeight;
                OnMove();
                break;

            case ArcSeg arc:
                EndX = arc.EndPoint.X;
                EndY = arc.EndPoint.Y;
                EndZ = cutHeight;
                ArcCentreX = arc.Center.X;
                ArcCentreY = arc.Center.Y;
                ArcAngle = arc.SweepAngle;
                OnArc();
                break;

            default:
                throw new NotSupportedException(move.Geometry.GetType().Name);
        }

        Commit();
    }

    /// <summary>Pomak je emitiran — „trenutna" pozicija postaje krajnja (Lua currentX/Y/Z).</summary>
    private void Commit()
    {
        CurrentX = EndX;
        CurrentY = EndY;
        CurrentZ = EndZ;
    }

    protected abstract void OnInit();

    protected abstract void OnRapid();

    protected abstract void OnMove();

    protected abstract void OnArc();

    protected abstract void OnPenDown();

    protected abstract void OnPenUp();

    protected abstract void OnFinish();

    protected virtual void OnToolChange()
    {
    }

    protected virtual void OnNewOperation(string name) => Post.Text(" (Operation: ", name, ")\n");
}
