# forms

Forms the City of Ithaca asks applicants to fill in, **exactly as received, never edited**.

`forms.yaml` records, for each file: what it is, who shared it and when, and its SHA-256 fingerprint (proves the file
hasn't changed). A form is not law, so it is not in `1_source_documents/` and no rule quotes it: Gordium's Excel
export (`packages/excel_export`) copies its layout word for word, and its tests read that layout from the file here.
