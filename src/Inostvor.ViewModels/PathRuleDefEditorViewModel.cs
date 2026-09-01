// ADR-045 A-8.2b.3: uklonjeno. Ovaj editor VM bio je vezan na legacy PathRuleDef, koji od storage swapa više
// nije UI/storage model (nema inverznog mapiranja ConditionRuleDef → PathRuleDef). Biblioteka je privremeno
// read-only; pravi „KADA/TADA" (ConditionRuleDef) editor dolazi u A-8.3. Datoteku obrisati preko `git rm`.
