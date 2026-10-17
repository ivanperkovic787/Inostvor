# CommonV6 — obvezni regresijski skup certifikatora

`regression_set_v6b.jsonl` je bajtna kopija `artifacts/c6/regression_set_v6b.jsonl`. Datoteka je u JSON Lines formatu s LF krajevima redaka. U `.gitattributes` je označena s `-text`, pa git ne mijenja krajeve redaka.

- SHA-256 sirovih bajtova: `daaf06e71a5e489e37dfe5683dcc9a2c745412d641115fed8854e5a88f3f1ce9` (56 323 B).
- Sadržaj: 16 zapisa. To je 8 slučajeva iz plana Common v6 §4.5, svaki u dvije vrste: `v6` daje `PROSLO`, `grubo` daje `NEDOKAZANO`. Ugovor je u `docs/design/R3-DWG-PLAN.md`, §16.18.
- Pravilo za budući C# gate: gate najprije provjerava SHA-256. Ako datoteka nedostaje ili se hash ne podudara, gate odmah staje, prije ijedne usporedbe. Ishodi C# certifikatora moraju biti jednaki polju `ishod_prototipa` u svih 16 zapisa.
- Datoteka se ne uređuje ni zamjenjuje. Za novi skup koristi se nova datoteka, novi hash i nova odluka vlasnika.

Status: Common v6 je NO-GO za implementaciju. Ovaj skup je samo pripremljen za taj gate i ničim ga ne odobrava.
