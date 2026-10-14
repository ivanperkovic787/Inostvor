# R3-A — kopija C0.1 spikea za ACadSharp 3.8.0

Nije dio `Inostvor.sln`; aplikacija ga ne referencira (isti `spikes/Directory.Build.props`). Izvorni
`spikes/C0-1-DwgReadSpike` (ACadSharp 2.3.1-beta) ostaje nepromijenjen i služi kao osnovica.

Razlike prema izvorniku:

- paket `ACadSharp` 3.8.0;
- čita isti korpus iz `spikes/C0-1-DwgReadSpike/ulaz/` (samo čitanje), piše u `spikes/R3A-DwgReadSpike380/izlaz/<vrijeme>/`;
- zaobilaženje `Layer.IsOn` za R13/R14 je isključeno: mjeri se je li greška popravljena;
- pretvorba B (uključujući vlastito uzorkovanje SPLINE-a) je ista kao u izvorniku, da usporedba bude 1:1;
- novi odjeljak „R3-A mjerenja": SPLINE zastavice / `IsClosed` / geometrijska zatvorenost / DXF 70, REGION/3DSOLID
  (`ModelerGeometry`), proxy, stari POLYLINE, normale ≠ +Z, slojevi DWG prema referentnom DXF-u, jedinice;
- oštećene KOPIJE svakog DWG-a (odrezan na pola, na 256 B, 64 B invertirano) samo u `izlaz/`, čitanje s rokom 30 s.

```powershell
dotnet run --project spikes\R3A-DwgReadSpike380 -c Release
```
