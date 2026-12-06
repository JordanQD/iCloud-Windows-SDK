/// Read a single note's document from CloudKit independently of a Notes delta.
pub async fn fetch_selected_note(
    http: &reqwest::Client, root: &str, params: Vec<(String, String)>, guid: &str,
) -> Result<Note> {
    let client = ZoneClient::new(http, root, CONTAINER, params);
    let mut record = client.lookup_record(ZONE, guid).await?
        .ok_or_else(|| Error::Refused("Apple no longer has that note.".into()))?;
    if let Some(url) = asset_url(&record) {
        let bytes = download(http, &url).await
            .ok_or_else(|| Error::Refused("Apple's note document could not be downloaded.".into()))?;
        put_asset_body(&mut record, &bytes);
    }
    note_from_record(&record).filter(|note| note.body.is_some())
        .ok_or_else(|| Error::Refused("Apple's note document could not be read.".into()))
}

#[cfg(test)]
mod windows_selected_note_tests {
    use super::*;

    #[test]
    fn selected_note_decoder_keeps_existing_checklist_format() {
        use crate::ckdocument::{self, Run};
        let text = "😀 first\nsecond\n";
        let runs = [
            Run { length: 9, style: Some(103), checked: Some(false), ..Run::default() },
            Run { length: 7, style: Some(103), checked: Some(true), ..Run::default() },
        ];
        let encoded = ckdocument::replace_rich_in_base64(
            &ckdocument::text_to_base64(text), text, &runs,
        ).unwrap();
        let record = serde_json::json!({
            "recordName": "fixture",
            "fields": { "TextDataEncrypted": { "value": encoded } },
        });
        let fetched = note_from_record(&record).unwrap();
        assert_eq!(fetched.body.as_deref(), Some(text));
        let actual: Vec<Run> = serde_json::from_str(&fetched.runs.unwrap()).unwrap();
        assert!(same_formatting(text, &actual, &runs));
    }

    #[test]
    fn locked_note_record_syncs_into_library_as_locked_and_readonly() {
        let mut library = quince_core::Library::in_memory().unwrap();
        let record = serde_json::json!({
            "recordName": "Note/locked-1",
            "recordType": "PasswordProtectedNote",
            "recordChangeTag": "tag1",
            "fields": {
                "TitleEncrypted": { "type": "ENCRYPTED_BYTES", "value": "U2VjcmV0" },
                "CryptoSalt": { "type": "BYTES", "value": "AQIDBA==" },
                "CryptoWrappedKey": { "type": "BYTES", "value": "BQYHCA==" },
            },
        });
        let fetch = NotesFetch {
            records: vec![record],
            token: Some("tok-1".into()),
            incremental: false,
        };
        let (folders, notes, token) = apply_cloudkit(&mut library, fetch).unwrap();
        assert_eq!((folders, notes, token.as_deref()), (0, 1, Some("tok-1")));
        let stored = library.notes(None).unwrap();
        assert_eq!(stored.len(), 1);
        assert_eq!(stored[0].guid, "Note/locked-1");
        assert!(stored[0].locked);
        assert!(!stored[0].editable);
    }
}
