using CommunityToolkit.Mvvm.ComponentModel;
using Inostvor.Cad;

namespace Inostvor.ViewModels.Cad;

/// <summary>
/// Postavke Vector Texta (kartica „Vector Text” u stilu Vectrica). Dijele ih kartica i naredba VTEXT: promjena u kartici odmah osvježava pregled,
/// a opcije upisane u naredbenom retku (Height, Font, Align, Spacing, Box, Curve, ...) mijenjaju karticu. Postavke se pamte između poziva naredbe.
/// Mod: 0 = ravna linija, 1 = tekst u okviru (Bounding Box), 2 = tekst na krivulji. Poravnanje: 0 = lijevo, 1 = sredina, 2 = desno.
/// Položaj na krivulji: 0 = iznad, 1 = na krivulji, 2 = ispod.
/// </summary>
public sealed class CadVectorTextSettings : ObservableObject
{
    private string _text = string.Empty;
    private string _family = string.Empty;
    private double _height = 10;
    private double _spacingPercent = 100;
    private bool _stretch;
    private double _offset;
    private bool _otherSide;
    private bool _alignToCurve = true;
    private int _mode;
    private int _alignment;
    private int _placement;
    private readonly HashSet<string> _favorites = new(StringComparer.OrdinalIgnoreCase);
    private bool _favoritesOnly;
    private int _margin;
    private int _verticalStretch;
    private int _horizontalStretch;
    private IReadOnlyList<string> _families = [];
    private string _hint = string.Empty;
    private bool _curveSelected;

    /// <summary>Tekst jedne linije koji se pretvara u konture.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasText));
            }
        }
    }

    /// <summary>Tekst nije prazan (gumb „U redu” u kartici je omogućen).</summary>
    public bool HasText => !string.IsNullOrWhiteSpace(_text);

    /// <summary>Obitelj fonta; prazno = zadani font (Arial ako postoji).</summary>
    public string Family
    {
        get => _family;
        set
        {
            // Popis se može filtrirati (samo favoriti): padajući izbornik tada šalje null, a odabrani font ostaje.
            if (value is not null && SetProperty(ref _family, value))
            {
                OnPropertyChanged(nameof(IsFavorite));
            }
        }
    }

    /// <summary>Omiljeni fontovi (Favoriti/Stencil), ne razlikuje velika i mala slova.</summary>
    public IReadOnlyCollection<string> Favorites => _favorites;

    /// <summary>Promijenjen je popis favorita (aplikacija ga sprema).</summary>
    public event EventHandler? FavoritesChanged;

    /// <summary>Zamjenjuje popis favorita (pri pokretanju); ne podiže <see cref="FavoritesChanged"/>.</summary>
    public void SetFavorites(IEnumerable<string> families)
    {
        ArgumentNullException.ThrowIfNull(families);
        _favorites.Clear();
        foreach (var family in families.Where(f => !string.IsNullOrWhiteSpace(f)))
        {
            _favorites.Add(family.Trim());
        }

        NotifyFavorites();
    }

    /// <summary>Trenutni font je među favoritima; postavljanje ga dodaje odnosno uklanja.</summary>
    public bool IsFavorite
    {
        get => !string.IsNullOrEmpty(_family) && _favorites.Contains(_family);
        set
        {
            if (string.IsNullOrEmpty(_family) || value == IsFavorite)
            {
                return;
            }

            _ = value ? _favorites.Add(_family) : _favorites.Remove(_family);
            NotifyFavorites();
            FavoritesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Popis fonta prikazuje samo favorite.</summary>
    public bool FavoritesOnly
    {
        get => _favoritesOnly;
        set
        {
            if (SetProperty(ref _favoritesOnly, value))
            {
                RaiseVisibleFamilies();
            }
        }
    }

    private bool _singleLineOnly;
    private Func<string, bool>? _singleLineProbe;
    private readonly Dictionary<string, bool> _singleLineCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Popis fonta prikazuje samo jednolinijske fontove (otvoreni potezi slova): za rezanje tankih slova po sredini linije.</summary>
    public bool SingleLineOnly
    {
        get => _singleLineOnly;
        set
        {
            if (SetProperty(ref _singleLineOnly, value))
            {
                RaiseVisibleFamilies();
            }
        }
    }

    /// <summary>Provjera je li font jednolinijski (izvor obrisa); rezultati se pamte jer provjera čita obrise znakova.</summary>
    internal Func<string, bool>? SingleLineProbe
    {
        get => _singleLineProbe;
        set
        {
            _singleLineProbe = value;
            _singleLineCache.Clear();
            RaiseVisibleFamilies();
        }
    }

    private bool IsSingleLineFamily(string family)
    {
        if (_singleLineProbe is null)
        {
            return false;
        }

        if (!_singleLineCache.TryGetValue(family, out var single))
        {
            single = _singleLineProbe(family);
            _singleLineCache[family] = single;
        }

        return single;
    }

    /// <summary>Fontovi u padajućem popisu: svi ili samo favoriti i/ili jednolinijski (uz trenutni font da odabir ostane vidljiv).</summary>
    public IReadOnlyList<string> VisibleFamilies
        => !_favoritesOnly && !_singleLineOnly
            ? _families
            : [.. _families.Where(f => string.Equals(f, _family, StringComparison.Ordinal)
                || ((!_favoritesOnly || _favorites.Contains(f)) && (!_singleLineOnly || IsSingleLineFamily(f))))];

    /// <summary>
    /// Novi popis fontova: padajući izbornik pri zamjeni popisa izgubi odabrani font i ne pita model ponovno, pa ostane prazan
    /// (i otvara se po sredini popisa). Zato se uz popis uvijek ponovno javlja i trenutni font.
    /// </summary>
    private void RaiseVisibleFamilies()
    {
        OnPropertyChanged(nameof(VisibleFamilies));
        OnPropertyChanged(nameof(Family));
    }

    private void NotifyFavorites()
    {
        OnPropertyChanged(nameof(Favorites));
        OnPropertyChanged(nameof(IsFavorite));
        RaiseVisibleFamilies();
    }

    /// <summary>Visina velikih slova u jedinicama crteža (> 0).</summary>
    public double Height
    {
        get => _height;
        set
        {
            if (value > 0 && double.IsFinite(value))
            {
                SetProperty(ref _height, value);
            }
        }
    }

    /// <summary>Razmak znakova u postocima prirodnog (50–400).</summary>
    public double SpacingPercent
    {
        get => _spacingPercent;
        set
        {
            if (double.IsFinite(value))
            {
                SetProperty(ref _spacingPercent, Math.Clamp(value, 50, 400));
            }
        }
    }

    /// <summary>Bounding Box: rastegni tekst neovisno po širini i visini (inače uniformno).</summary>
    public bool Stretch
    {
        get => _stretch;
        set => SetProperty(ref _stretch, value);
    }

    private bool _keepFrame = true;

    /// <summary>Tekst u okviru: okvir ostaje na crtežu kao zatvoreni pravokutnik (npr. pločica s centriranim tekstom). Zadano uključeno.</summary>
    public bool KeepFrame
    {
        get => _keepFrame;
        set => SetProperty(ref _keepFrame, value);
    }

    /// <summary>Odmak od krivulje (Above/Below), ≥ 0.</summary>
    public double Offset
    {
        get => _offset;
        set
        {
            if (value >= 0 && double.IsFinite(value))
            {
                SetProperty(ref _offset, value);
            }
        }
    }

    /// <summary>Tekst s druge strane krivulje (obrnut smjer prolaza).</summary>
    public bool OtherSide
    {
        get => _otherSide;
        set => SetProperty(ref _otherSide, value);
    }

    /// <summary>Znakovi prate tangentu krivulje (Align to Curve); isključeno = Keep Vertical.</summary>
    public bool AlignToCurve
    {
        get => _alignToCurve;
        set
        {
            if (SetProperty(ref _alignToCurve, value))
            {
                OnPropertyChanged(nameof(KeepVertical));
            }
        }
    }

    /// <summary>Suprotno od <see cref="AlignToCurve"/>: znakovi ostaju uspravni (Keep Vertical).</summary>
    public bool KeepVertical
    {
        get => !_alignToCurve;
        set => AlignToCurve = !value;
    }

    /// <summary>Mod rasporeda (0 ravna linija, 1 okvir, 2 krivulja).</summary>
    public int ModeIndex
    {
        get => _mode;
        set
        {
            if (SetProperty(ref _mode, Math.Clamp(value, 0, 2)))
            {
                OnPropertyChanged(nameof(IsStraight));
                OnPropertyChanged(nameof(IsBox));
                OnPropertyChanged(nameof(IsCurve));
            }
        }
    }

    /// <summary>Poravnanje (0 lijevo, 1 sredina, 2 desno).</summary>
    public int AlignmentIndex
    {
        get => _alignment;
        set => SetProperty(ref _alignment, Math.Clamp(value, 0, 2));
    }

    /// <summary>Položaj na krivulji (0 iznad, 1 na krivulji, 2 ispod).</summary>
    public int PlacementIndex
    {
        get => _placement;
        set => SetProperty(ref _placement, Math.Clamp(value, 0, 2));
    }

    /// <summary>Margina teksta u okviru (0 bez, 1 normalna 80%, 2 široka 60%).</summary>
    public int MarginIndex
    {
        get => _margin;
        set => SetProperty(ref _margin, Math.Clamp(value, 0, 2));
    }

    /// <summary>Okomito popunjavanje okvira (0 bez, 1 razmak redaka, 2 znakovi).</summary>
    public int VerticalStretchIndex
    {
        get => _verticalStretch;
        set => SetProperty(ref _verticalStretch, Math.Clamp(value, 0, 2));
    }

    /// <summary>Vodoravno popunjavanje okvira (0 bez, 1 razmaci riječi, 2 kerning, 3 širina znakova).</summary>
    public int HorizontalStretchIndex
    {
        get => _horizontalStretch;
        set => SetProperty(ref _horizontalStretch, Math.Clamp(value, 0, 3));
    }

    internal CadBoxVerticalStretch VerticalStretch
    {
        get => (CadBoxVerticalStretch)_verticalStretch;
        set => VerticalStretchIndex = (int)value;
    }

    internal CadBoxHorizontalStretch HorizontalStretch
    {
        get => (CadBoxHorizontalStretch)_horizontalStretch;
        set => HorizontalStretchIndex = (int)value;
    }

    internal CadBoxMargin Margin
    {
        get => (CadBoxMargin)_margin;
        set => MarginIndex = (int)value;
    }

    public bool IsStraight => _mode == 0;

    public bool IsBox => _mode == 1;

    public bool IsCurve => _mode == 2;

    /// <summary>Za tekst na krivulji: krivulja je odabrana na crtežu (prozor „Tekst na krivulji” tada može stvoriti tekst).</summary>
    public bool CurveSelected
    {
        get => _curveSelected;
        internal set => SetProperty(ref _curveSelected, value);
    }

    /// <summary>Instalirani fontovi (popunjava ih preglednik iz izvora obrisa).</summary>
    public IReadOnlyList<string> Families
    {
        get => _families;
        internal set
        {
            if (SetProperty(ref _families, value))
            {
                // Prazan izbor fonta u kartici zbunjuje (izgleda kao da font nije odabran): pokaži zadani (Arial, inače prvi).
                if (string.IsNullOrEmpty(_family) && value is { Count: > 0 })
                {
                    Family = value.FirstOrDefault(f => string.Equals(f, "Arial", StringComparison.OrdinalIgnoreCase)) ?? value[0];
                }

                RaiseVisibleFamilies();
            }
        }
    }

    private string _problem = string.Empty;

    /// <summary>Zašto pregled teksta trenutno nije moguć (npr. tekst je dulji od krivulje); prazno kad je sve u redu. Prikazuje se u kartici.</summary>
    public string Problem
    {
        get => _problem;
        internal set
        {
            if (SetProperty(ref _problem, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasProblem));
            }
        }
    }

    /// <summary>Postoji poruka o problemu (kartica je prikazuje).</summary>
    public bool HasProblem => _problem.Length > 0;

    /// <summary>Tekst trenutnog upita naredbe (što kartica očekuje od korisnika).</summary>
    public string Hint
    {
        get => _hint;
        internal set => SetProperty(ref _hint, value ?? string.Empty);
    }

    internal CadTextAlignment Alignment
    {
        get => (CadTextAlignment)_alignment;
        set => AlignmentIndex = (int)value;
    }

    internal CadTextPlacement Placement
    {
        get => (CadTextPlacement)_placement;
        set => PlacementIndex = (int)value;
    }

    internal double Spacing
    {
        get => _spacingPercent / 100.0;
        set => SpacingPercent = value * 100.0;
    }
}
