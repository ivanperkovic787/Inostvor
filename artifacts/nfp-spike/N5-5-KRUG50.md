# N5.5 — Dijagnostika: krug50@0 vs krug50@90

Generirano: 2026-09-30 20:22 — `NfpCircleEquivalenceDiagnosticTests` (trait `Mjerenje`).

Razmak 5 mm, tessellacija 0.05 mm, kriterij ekvivalencije Hausdorff ≤ 0.10 mm. `krug80` je kontrola (u mjerenju spojen).

## krug50

| kut | segmenti konture (orijentirane) | vrhova sirovo | vrhova napuhano | okvir napuhanog [mm] | prvi vrh | zadnji vrh | faza prvog vrha [°] |
|---|---|---|---|---|---|---|---|
| 0 | luk r=25 start=0° sweep=360° | 50 | 100 | 54.99 × 54.902 (min -2.495, -2.451) | (-2.495, 24.843) | (-2.495, 25.157) | -179.673 |
| 90 | luk r=25 start=90° sweep=360° | 50 | 100 | 54.902 × 54.99 (min -52.451, -2.495) | (-52.451, 23.43) | (-52.451, 26.57) | -176.727 |

| korak | vrijednost |
|---|---|
| razlika okvira ΔW / ΔH | 0.088 / 0.088 mm |
| predfiltar (≤ 0.20 mm) | prošao |
| Hausdorff, poravnanje po min okviru (POSTOJEĆI kriterij) | **0.1074 mm** → NISU ekvivalentni |
| Hausdorff, poravnanje po težištu (samo dijagnostika) | **0.0455 mm** |
| najdalja točka (min okvir) | (6.366, 45.143), 0.1074 mm |
| pomak koji uvodi poravnanje po min okviru (0° − 90°) | (49.956, 0.044) |
| pomak koji uvodi poravnanje po težištu (0° − 90°) | (50, -0) |
| razlika tih dvaju pomaka | 0.0622 mm |

## krug80

| kut | segmenti konture (orijentirane) | vrhova sirovo | vrhova napuhano | okvir napuhanog [mm] | prvi vrh | zadnji vrh | faza prvog vrha [°] |
|---|---|---|---|---|---|---|---|
| 0 | luk r=40 start=0° sweep=360° | 63 | 126 | 84.947 × 84.974 (min -2.45, -2.487) | (-2.45, 38.006) | (-2.45, 41.994) | -177.311 |
| 90 | luk r=40 start=90° sweep=360° | 63 | 126 | 84.974 × 84.947 (min -82.487, -2.45) | (-82.487, 39.066) | (-82.387, 43.052) | -178.741 |

| korak | vrijednost |
|---|---|
| razlika okvira ΔW / ΔH | 0.027 / 0.027 mm |
| predfiltar (≤ 0.20 mm) | prošao |
| Hausdorff, poravnanje po min okviru (POSTOJEĆI kriterij) | **0.0892 mm** → ekvivalentni |
| Hausdorff, poravnanje po težištu (samo dijagnostika) | **0.0379 mm** |
| najdalja točka (min okvir) | (71.301, 11.213), 0.0892 mm |
| pomak koji uvodi poravnanje po min okviru (0° − 90°) | (80.037, -0.037) |
| pomak koji uvodi poravnanje po težištu (0° − 90°) | (80, -0) |
| razlika tih dvaju pomaka | 0.0523 mm |

