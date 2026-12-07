//! Key viewer choices another program made before ElementNote ran.
//!
//! ADOFAI Mod Manager's welcome lets a new player choose their keys right
//! after installing Element, when ElementNote has never started and has no
//! store yet. It writes `pending-keys.json` into ElementNote's data folder:
//!
//! ```json
//! { "tab": "hand-10k", "keys": ["TAB", "1", "2", "E", ...], "foot": "foot-0k" }
//! ```
//!
//! The next start puts those keys into that hand tab and shows it, shows the
//! `foot` tab if one is given, and then removes the file, so it applies once
//! whether the store is new or old.

use std::{fs, path::Path};

use serde::Deserialize;

use crate::models::{AppStoreData, KeySlot, KeyViewerKind};

pub(crate) const PENDING_KEYS_FILE: &str = "pending-keys.json";

#[derive(Deserialize)]
struct PendingKeys {
    tab: String,
    keys: Vec<String>,
    /// The foot tab to show; its keys stay as they are.
    #[serde(default)]
    foot: Option<String>,
}

fn has_tab(state: &AppStoreData, id: &str, kind: KeyViewerKind) -> bool {
    state
        .custom_tabs
        .iter()
        .any(|tab| tab.id == id && tab.viewer_kind == kind)
}

/// Applies the waiting choices to `state`. Returns true when the state changed.
///
/// The hand keys and the foot tab are checked on their own, so a part that
/// doesn't fit is logged and skipped without dropping the other. The file is
/// left for [`remove_pending_keys`] to delete, so it never blocks the next start.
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
    let mut changed = false;
    let slots = state.key_positions.get(&pending.tab).map_or(0, Vec::len);
    let usable = pending
        .keys
        .iter()
        .all(|key| !key.trim().is_empty() && key.trim() == key);
    if has_tab(state, &pending.tab, KeyViewerKind::Hand) && slots == pending.keys.len() && usable {
        state.keys.insert(
            pending.tab.clone(),
            pending.keys.into_iter().map(KeySlot::Single).collect(),
        );
        state.selected_viewer_tabs.hand = pending.tab.clone();
        state.selected_key_type = pending.tab;
        changed = true;
    } else {
        log::warn!(
            "[Store] Ignored the keys in {PENDING_KEYS_FILE}: {} keys for tab {:?}, which has {slots} keys",
            pending.keys.len(),
            pending.tab
        );
    }
    if let Some(foot) = pending.foot {
        if has_tab(state, &foot, KeyViewerKind::Foot) {
            state.selected_viewer_tabs.foot = foot;
            changed = true;
        } else {
            log::warn!("[Store] Ignored the foot tab {foot:?} in {PENDING_KEYS_FILE}");
        }
    }
    if changed {
        log::info!("[Store] Applied {PENDING_KEYS_FILE}");
    }
    changed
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
    fn shows_the_foot_tab_it_names_and_skips_one_that_is_not_a_foot_tab() {
        let dir = tempfile::tempdir().unwrap();
        let mut state = fresh(dir.path());
        assert_eq!(state.selected_viewer_tabs.foot, "foot-4k");
        write(
            dir.path(),
            r#"{"tab":"hand-4k","keys":["D","F","J","K"],"foot":"foot-0k"}"#,
        );
        assert!(apply_pending_keys(dir.path(), &mut state));
        assert_eq!(state.selected_viewer_tabs.foot, "foot-0k");
        assert_eq!(keys(&state, "foot-4k"), ["F8", "F7", "F4", "F3"]);

        // A bad foot tab doesn't stop the hand keys, and bad hand keys don't stop the foot tab.
        let mut state = fresh(dir.path());
        write(
            dir.path(),
            r#"{"tab":"hand-4k","keys":["D","F","J","K"],"foot":"hand-8k"}"#,
        );
        assert!(apply_pending_keys(dir.path(), &mut state));
        assert_eq!(state.selected_viewer_tabs.hand, "hand-4k");
        assert_eq!(state.selected_viewer_tabs.foot, "foot-4k");
        let mut state = fresh(dir.path());
        write(
            dir.path(),
            r#"{"tab":"hand-4k","keys":["D"],"foot":"foot-0k"}"#,
        );
        assert!(apply_pending_keys(dir.path(), &mut state));
        assert_eq!(state.selected_viewer_tabs.hand, "hand-16k");
        assert_eq!(state.selected_viewer_tabs.foot, "foot-0k");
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
