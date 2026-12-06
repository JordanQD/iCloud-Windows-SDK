fn tombstone_note_target(name: &str) -> Option<String> {
    if name.starts_with("Note_UserSpecific")
        || name.starts_with("PasswordProtectedNote_UserSpecific")
        || name.starts_with("PasswordProtectedNote/")
    {
        let suffix = name.rsplit('/').next()?;
        if !suffix.is_empty() && suffix != name {
            return Some(suffix.to_string());
        }
    }
    None
}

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
        let stored = library.note("Note/locked-1").unwrap().expect("locked note stored");
        assert_eq!(stored.guid, "Note/locked-1");
        assert!(stored.locked);
        assert!(!stored.editable);
    }

    #[test]
    fn locked_note_marked_for_deletion_is_removed_on_incremental_sync() {
        let mut library = quince_core::Library::in_memory().unwrap();
        let initial = serde_json::json!({
            "recordName": "LOCKED-1",
            "recordType": "PasswordProtectedNote",
            "recordChangeTag": "tag1",
            "fields": {
                "TitleEncrypted": { "type": "ENCRYPTED_BYTES", "value": "U2VjcmV0" },
                "CryptoSalt": { "type": "BYTES", "value": "AQIDBA==" },
                "CryptoWrappedKey": { "type": "BYTES", "value": "BQYHCA==" },
            },
        });
        apply_cloudkit(&mut library, NotesFetch {
            records: vec![initial],
            token: Some("tok-1".into()),
            incremental: false,
        }).unwrap();
        assert!(library.note("LOCKED-1").unwrap().is_some());

        let marked = serde_json::json!({
            "recordName": "LOCKED-1",
            "recordType": "PasswordProtectedNote",
            "fields": {
                "MarkedForDeletion": { "type": "INT64", "value": 1 },
            },
        });
        apply_cloudkit(&mut library, NotesFetch {
            records: vec![marked],
            token: Some("tok-2".into()),
            incremental: true,
        }).unwrap();
        assert!(library.note("LOCKED-1").unwrap().is_none());
    }

    #[test]
    fn locked_note_user_specific_tombstone_removes_old_locked_note() {
        let mut library = quince_core::Library::in_memory().unwrap();
        let initial = serde_json::json!({
            "recordName": "LOCKED-2",
            "recordType": "PasswordProtectedNote",
            "recordChangeTag": "tag1",
            "fields": {
                "TitleEncrypted": { "type": "ENCRYPTED_BYTES", "value": "U2VjcmV0" },
            },
        });
        apply_cloudkit(&mut library, NotesFetch {
            records: vec![initial],
            token: Some("tok-1".into()),
            incremental: false,
        }).unwrap();
        assert!(library.note("LOCKED-2").unwrap().is_some());

        let tombstone = serde_json::json!({
            "recordName": "PasswordProtectedNote_UserSpecific::_abc/LOCKED-2",
            "deleted": true,
        });
        apply_cloudkit(&mut library, NotesFetch {
            records: vec![tombstone],
            token: Some("tok-2".into()),
            incremental: true,
        }).unwrap();
        assert!(library.note("LOCKED-2").unwrap().is_none());
    }

    #[test]
    fn locked_note_user_specific_password_protected_ref_removes_note() {
        let mut library = quince_core::Library::in_memory().unwrap();
        let initial = serde_json::json!({
            "recordName": "LOCKED-3",
            "recordType": "PasswordProtectedNote",
            "recordChangeTag": "tag1",
            "fields": {
                "TitleEncrypted": { "type": "ENCRYPTED_BYTES", "value": "U2VjcmV0" },
            },
        });
        apply_cloudkit(&mut library, NotesFetch {
            records: vec![initial],
            token: Some("tok-1".into()),
            incremental: false,
        }).unwrap();

        let user_specific = serde_json::json!({
            "recordName": "PasswordProtectedNote_UserSpecific/LOCKED-3",
            "recordType": "PasswordProtectedNote_UserSpecific",
            "fields": {
                "PasswordProtectedNote": { "value": { "recordName": "LOCKED-3" } },
                "Deleted": { "type": "INT64", "value": 1 },
            },
        });
        apply_cloudkit(&mut library, NotesFetch {
            records: vec![user_specific],
            token: Some("tok-2".into()),
            incremental: true,
        }).unwrap();
        assert!(library.note("LOCKED-3").unwrap().is_none());
    }
}
