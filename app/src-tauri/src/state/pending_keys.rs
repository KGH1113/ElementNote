//! Keys another program picked for a hand key viewer before ElementNote ran.
//!
//! ADOFAI Mod Manager's welcome lets a new player choose their keys right
//! after installing Element, when ElementNote has never started and has no
//! store yet. It writes `pending-keys.json` into ElementNote's data folder:
//!
//! ```json
//! { "tab": "hand-16k", "keys": ["TAB", "1", "2", "E", ...] }
//! ```
//!
//! The next start puts those keys into that tab, shows that tab, and then
//! removes the file, so it applies once whether the store is new or old.

use std::{fs, path::Path};

use serde::Deserialize;

use crate::models::{AppStoreData, KeySlot, KeyViewerKind};

pub(crate) const PENDING_KEYS_FILE: &str = "pending-keys.json";

#[derive(Deserialize)]
struct PendingKeys {
    tab: String,
    keys: Vec<String>,
}

/// Applies the waiting keys to `state`. Returns true when the state changed.
///
/// A file that can't be used is logged and left for [`remove_pending_keys`]
/// to delete, so a bad file never blocks the next start.
pub(crate) fn apply_pending_keys(dir: &Path, state: &mut AppStoreData) -> bool {
    let path = dir.join(PENDING_KEYS_FILE);
    let Ok(content) = fs::read(&path) else {
        return false;
    };
    let pending: PendingKeys = match serde_json::from_slice(&content) {
        Ok(pending) => pending,
        Err(err) => {
            log::warn!("[Store] Ignored {PENDING_KEYS_FILE}: {err}");
            return false;
        }
    };
    let is_hand_tab = state
        .custom_tabs
        .iter()
        .any(|tab| tab.id == pending.tab && tab.viewer_kind == KeyViewerKind::Hand);
    let slots = state.key_positions.get(&pending.tab).map_or(0, Vec::len);
    let usable = pending
        .keys
        .iter()
        .all(|key| !key.trim().is_empty() && key.trim() == key);
    if !is_hand_tab || slots != pending.keys.len() || !usable {
        log::warn!(
            "[Store] Ignored {PENDING_KEYS_FILE}: {} keys for tab {:?}, which has {slots} keys",
            pending.keys.len(),
            pending.tab
        );
        return false;
    }
    state.keys.insert(
        pending.tab.clone(),
        pending.keys.into_iter().map(KeySlot::Single).collect(),
    );
    state.selected_viewer_tabs.hand = pending.tab.clone();
    state.selected_key_type = pending.tab;
    log::info!("[Store] Applied keys from {PENDING_KEYS_FILE}");
    true
}

/// Deletes the file once the store that holds its keys has been saved.
pub(crate) fn remove_pending_keys(dir: &Path) {
    let path = dir.join(PENDING_KEYS_FILE);
    match fs::remove_file(&path) {
        Ok(()) => {}
        Err(err) if err.kind() == std::io::ErrorKind::NotFound => {}
        Err(err) => log::warn!("[Store] Couldn't remove {}: {err}", path.display()),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::state::{initial_state::initial_state, migration::normalize_state};

    fn fresh(dir: &Path) -> AppStoreData {
        normalize_state(initial_state(dir))
    }

    fn write(dir: &Path, json: &str) {
        fs::write(dir.join(PENDING_KEYS_FILE), json).unwrap();
    }

    fn keys(state: &AppStoreData, tab: &str) -> Vec<String> {
        state.keys[tab].iter().map(KeySlot::canonical).collect()
    }

    #[test]
    fn puts_the_keys_into_the_tab_and_shows_it() {
        let dir = tempfile::tempdir().unwrap();
        let mut state = fresh(dir.path());
        write(dir.path(), r#"{"tab":"hand-4k","keys":["D","F","J","K"]}"#);
        assert!(apply_pending_keys(dir.path(), &mut state));
        assert_eq!(keys(&state, "hand-4k"), ["D", "F", "J", "K"]);
        assert_eq!(state.selected_viewer_tabs.hand, "hand-4k");
        assert_eq!(state.selected_key_type, "hand-4k");
        // Other tabs keep their own keys.
        assert_eq!(keys(&state, "hand-8k")[0], "TAB");
        remove_pending_keys(dir.path());
        assert!(!dir.path().join(PENDING_KEYS_FILE).exists());
    }

    #[test]
    fn ignores_a_file_that_does_not_fit_the_tab() {
        let dir = tempfile::tempdir().unwrap();
        let before = fresh(dir.path());
        for json in [
            r#"{"tab":"hand-4k","keys":["D","F","J"]}"#,
            r#"{"tab":"foot-2k","keys":["F8","F3"]}"#,
            r#"{"tab":"hand-missing","keys":[]}"#,
            r#"{"tab":"hand-4k","keys":["D","","J","K"]}"#,
            r#"{"tab":"hand-4k""#,
        ] {
            let mut state = before.clone();
            write(dir.path(), json);
            assert!(!apply_pending_keys(dir.path(), &mut state), "{json}");
            assert_eq!(state.keys, before.keys, "{json}");
            assert_eq!(
                state.selected_viewer_tabs, before.selected_viewer_tabs,
                "{json}"
            );
        }
    }

    #[test]
    fn does_nothing_without_a_file() {
        let dir = tempfile::tempdir().unwrap();
        let mut state = fresh(dir.path());
        assert!(!apply_pending_keys(dir.path(), &mut state));
        remove_pending_keys(dir.path());
    }

    #[test]
    fn a_first_launch_starts_with_the_waiting_keys_and_removes_the_file() {
        let dir = tempfile::tempdir().unwrap();
        write(
            dir.path(),
            r#"{"tab":"hand-8k","keys":["A","S","D","F","J","K","L","SEMICOLON"]}"#,
        );
        let store = crate::state::store::AppStore::initialize_for_test(dir.path()).unwrap();
        let state = store.snapshot();
        assert_eq!(keys(&state, "hand-8k")[7], "SEMICOLON");
        assert_eq!(state.selected_viewer_tabs.hand, "hand-8k");
        assert!(!dir.path().join(PENDING_KEYS_FILE).exists());
        drop(store);
        // The saved store keeps them after a restart.
        let store = crate::state::store::AppStore::initialize_for_test(dir.path()).unwrap();
        assert_eq!(keys(&store.snapshot(), "hand-8k")[0], "A");
    }
}
