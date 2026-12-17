use std::{
    collections::{BTreeSet, HashMap, HashSet},
    fs,
    path::{Path, PathBuf},
};

use base64::{engine::general_purpose::STANDARD as BASE64_STANDARD, Engine as _};
use tauri::{AppHandle, Manager, WebviewWindow};
use uuid::Uuid;

use crate::{
    commands::dialog::parented_file_dialog,
    commands::editor::{
        css::TabCssResponse,
        state::{emit_best_effort, publish_editor_change_after_key_runtime},
    },
    commands::{issue_mutation_ticket, run_blocking},
    custom_css::validate_css_path,
    defaults::{default_keys, default_positions},
    errors::{CmdResult, CommandError},
    models::{
        default_bar_count, default_missing_note_gradient_multipliers, normalize_key_mappings,
        rewrite_coupled_sprite_image_reference, AppStoreData, CustomCss, CustomCssPatch, CustomJs,
        CustomJsPatch, EditorCommitOrigin, EditorField, FontSettings, FontType, GradientSpec,
        GraphPositions, KeyMappings, KeyPosition, KeyPositions, KeySlot, KeyViewerKind,
        KnobPositions, LayerGroups, NoteSettings, NoteSettingsPatch, SelectedViewerTabs,
        SettingsPatchInput, SpritePositions, StatPositions, TabCss, TabCssOverrides,
        TabNoteSettings, POSITION_COLLECTION_FIELDS, SHADOW_BLUR_MAX, SHADOW_BLUR_MIN,
        SHADOW_OFFSET_MAX, SHADOW_OFFSET_MIN,
    },
    services::settings::apply_patch_to_store,
    state::{
        assets::image_asset::{import_image_bytes, import_image_file},
        editor::validate_history_restore_metadata,
        migration::{
            default_viewer_tabs, fill_missing_sprite_image_metrics, fold_stacked_ghost_keys,
            migrate_legacy_ghost_keys, migrate_legacy_sprite_wire,
        },
        tab_metadata::{
            legacy_tab_order, normalize_bar_count, normalize_tab_order,
            reconcile_custom_tab_metadata,
        },
        AppState,
    },
};

use super::{
    decode_image_data_url, for_each_key_and_ghost_mut, normalize_font_extension,
    normalize_image_extension, normalize_sound_extension, option_has_non_empty_text,
    EmbeddedLocalFont, EmbeddedLocalImage, EmbeddedLocalSound, PresetFile, PresetOperationResult,
    PRESET_LOCAL_IMAGE_PREFIX, PRESET_LOCAL_SOUND_PREFIX,
};

mod imported_assets;
mod validation;

use imported_assets::{
    merge_prepared_tab_preset_fonts, merge_tab_preset_fonts, prepare_tab_preset_fonts,
    restore_preset_local_fonts, restore_preset_local_images, restore_preset_local_sounds,
};
#[cfg(test)]
use imported_assets::{
    restore_position_image_reference, restore_preset_local_fonts_in_dir,
    restore_preset_local_images_in_dir, restore_preset_local_sounds_in_dir,
};
#[cfg(test)]
use validation::invalid_position_style_detail;
use validation::read_preset_file;
#[cfg(test)]
pub(crate) use validation::read_preset_file_for_simulation;

struct ResolvedFullPresetSettings {
    background_color: String,
    note_settings: NoteSettings,
    note_effect: bool,
    laboratory_enabled: bool,
    use_custom_css: bool,
    custom_css: CustomCss,
    use_custom_js: bool,
    custom_js: CustomJs,
}

struct ImportedCssPaths {
    global: Option<String>,
    tabs: Vec<String>,
}

/// 과거 프리셋에 없던 전역 필드는 현재 값을 보존해 신규 설정을 지우지 않음
fn resolve_full_preset_settings(
    preset: &mut PresetFile,
    current: &AppStoreData,
) -> ResolvedFullPresetSettings {
    ResolvedFullPresetSettings {
        background_color: preset
            .background_color
            .take()
            .unwrap_or_else(|| current.background_color.clone()),
        note_settings: preset
            .note_settings
            .take()
            .unwrap_or_else(|| current.note_settings.clone()),
        note_effect: preset.note_effect.unwrap_or(true),
        laboratory_enabled: preset
            .laboratory_enabled
            .unwrap_or(current.laboratory_enabled),
        use_custom_css: preset.use_custom_css.unwrap_or(current.use_custom_css),
        custom_css: preset
            .custom_css
            .take()
            .unwrap_or_else(|| current.custom_css.clone()),
        use_custom_js: preset.use_custom_js.unwrap_or(current.use_custom_js),
        custom_js: preset
            .custom_js
            .take()
            .unwrap_or_else(|| current.custom_js.clone()),
    }
}

#[tauri::command]
pub async fn preset_load(
    app: AppHandle,
    window: WebviewWindow,
) -> CmdResult<PresetOperationResult> {
    let picked = parented_file_dialog(&window, "ElementNote Preset", &["json"])
        .pick_file()
        .await;

    let Some(file) = picked else {
        return Ok(PresetOperationResult {
            success: false,
            error: None,
        });
    };
    let path = file.path().to_path_buf();
    let window_label = window.label().to_string();
    run_blocking(app, move |app, state| {
        preset_load_from_path(app, state, &window_label, path)
    })
    .await
}

fn preset_load_from_path(
    app: &AppHandle,
    state: &AppState,
    window_label: &str,
    path: PathBuf,
) -> CmdResult<PresetOperationResult> {
    state.ensure_mutation_allowed().map_err(CommandError::msg)?;
    let preset = read_preset_file(&path)?;
    load_full_preset(app, state, window_label, preset, FullPresetLoad::File)
}

/// Why every key viewer is being replaced at once.
pub(crate) enum FullPresetLoad {
    /// "Load all": undoable, and the font list becomes the file's.
    File,
    /// Element switched to the profile `owner`, whose key viewers these are.
    /// The undo history belonged to the profile before it and is dropped, and
    /// the font list keeps every font it had.
    Profile { owner: String },
}

const FULL_PRESET_FIELDS: &[EditorField] = &[
    EditorField::Keys,
    EditorField::KeyPositions,
    EditorField::StatPositions,
    EditorField::GraphPositions,
    EditorField::KnobPositions,
    EditorField::SpritePositions,
    EditorField::LayerGroups,
];

/// Reads a whole-viewer preset file, as "Load all" does.
pub(crate) fn read_full_preset(path: &Path) -> CmdResult<PresetFile> {
    read_preset_file(path)
}

/// Replaces every key viewer and the viewer settings with `preset`.
pub(crate) fn load_full_preset(
    app: &AppHandle,
    state: &AppState,
    window_label: &str,
    mut preset: PresetFile,
    purpose: FullPresetLoad,
) -> CmdResult<PresetOperationResult> {
    state.ensure_mutation_allowed().map_err(CommandError::msg)?;
    // The game's pages follow the selected viewers: tell it if this load moves them.
    let surfaces_before = state
        .store
        .with_state(crate::services::native_viewers::surface_signature);
    migrate_legacy_preset_tabs(&mut preset);
    // Only a profile's own file brings press counts back.
    let returning_counts = match purpose {
        FullPresetLoad::File => None,
        FullPresetLoad::Profile { .. } => preset.key_counters.take(),
    };
    let has_imported_global_css = preset.custom_css.is_some();
    let current = state.store.snapshot();
    let resolved_settings = resolve_full_preset_settings(&mut preset, &current);

    let mut keys = preset.keys.unwrap_or_else(|| default_keys().clone());
    normalize_key_mappings(&mut keys);
    let mut positions = preset
        .key_positions
        .unwrap_or_else(|| default_positions().clone());
    let mut stat_positions = preset.stat_positions.unwrap_or_default();
    let mut graph_positions = preset.graph_positions.unwrap_or_default();
    let mut knob_positions = preset.knob_positions.unwrap_or_default();
    let mut sprite_positions = preset.sprite_positions.unwrap_or_default();
    migrate_legacy_ghost_keys(&mut positions);
    fold_stacked_ghost_keys(&mut keys, &mut positions);
    // Element's v1 renderer consumes the stored font weights and counter stroke directly.
    // Keep those values intact instead of rewriting them to v2 typography flags.
    let mut custom_tabs = preset
        .custom_tabs
        .take()
        .unwrap_or_else(|| synthesize_custom_tabs(&keys));
    ensure_preset_viewer_tabs(&mut custom_tabs, &current.language);
    for tab in &custom_tabs {
        keys.entry(tab.id.clone()).or_default();
        positions.entry(tab.id.clone()).or_default();
    }
    let requested_selected_key_type = preset.selected_key_type;
    let requested_selected_viewer_tabs = preset.selected_viewer_tabs.unwrap_or_default();
    let preset_layer_groups = resolve_full_preset_layer_groups(preset.layer_groups, &keys);
    let preset_tab_css_overrides = preset
        .tab_css_overrides
        .map(|overrides| normalize_imported_tab_css_overrides(overrides, "preset_load"));

    let mut desired_settings = resolved_settings.note_settings;
    desired_settings.migrate_fade_position();
    let note_patch = NoteSettingsPatch {
        frame_limit: Some(desired_settings.frame_limit),
        speed: Some(desired_settings.speed),
        track_height: Some(desired_settings.track_height),
        reverse: Some(desired_settings.reverse),
        fade_position: Some(desired_settings.fade_position),
        fade_top_px: Some(desired_settings.fade_top_px),
        fade_bottom_px: Some(desired_settings.fade_bottom_px),
        reverse_fade_top_px: Some(desired_settings.reverse_fade_top_px),
        reverse_fade_bottom_px: Some(desired_settings.reverse_fade_bottom_px),
        delayed_note_enabled: Some(desired_settings.delayed_note_enabled),
        short_note_threshold_ms: Some(desired_settings.short_note_threshold_ms),
        short_note_min_length_px: Some(desired_settings.short_note_min_length_px),
        key_display_delay_ms: Some(desired_settings.key_display_delay_ms),
    };

    let css_use = resolved_settings.use_custom_css;
    let mut custom_css = resolved_settings.custom_css;
    normalize_imported_custom_css(&mut custom_css, "preset_load");
    let imported_css_paths = ImportedCssPaths {
        global: if has_imported_global_css {
            custom_css.path.clone()
        } else {
            None
        },
        tabs: preset_tab_css_overrides
            .as_ref()
            .into_iter()
            .flat_map(|overrides| overrides.values())
            .filter_map(|css| css.path.clone())
            .collect(),
    };
    let js_use = resolved_settings.use_custom_js;
    let custom_js = resolved_settings.custom_js;
    let font_settings = match preset.font_settings.take() {
        None => None,
        Some(mut fonts) => match purpose {
            FullPresetLoad::File => {
                restore_preset_local_fonts(
                    app,
                    &mut fonts,
                    preset.embedded_local_fonts.as_deref(),
                )?;
                Some(fonts)
            }
            // Another profile's key viewers may still use a font this one doesn't.
            FullPresetLoad::Profile { .. } => {
                merge_tab_preset_fonts(&current.font_settings, fonts, |fonts| {
                    restore_preset_local_fonts(app, fonts, preset.embedded_local_fonts.as_deref())
                })?
            }
        },
    };
    restore_preset_local_images(
        app,
        &mut positions,
        &mut stat_positions,
        &mut graph_positions,
        &mut knob_positions,
        &mut sprite_positions,
        preset.embedded_local_images.as_deref(),
    )?;
    restore_preset_local_sounds(
        app,
        &mut positions,
        &mut stat_positions,
        &mut graph_positions,
        &mut knob_positions,
        preset.embedded_local_sounds.as_deref(),
    )?;
    align_imported_key_collections(&mut keys, &mut positions);
    // 이름 길이·예약어로는 거절하지 않는다. 예전 앱이나 다른 사람이 만든 프리셋이
    // 통째로 안 열린다 - 손상 복구를 항목 단위로 하는 이 저장소 방침과 어긋난다.
    // 구조가 어긋난 것도 id로 결합이 확정되면 여기서 메운다. 아래 검증에 남는 것은
    // 대응을 추측해야 하는 손상뿐이다
    reconcile_custom_tab_metadata(&mut custom_tabs, &mut keys, &mut positions);
    // A preset saved with Raining switched off for every key keeps that look:
    // the retired switch becomes each key's own setting.
    if !resolved_settings.note_effect {
        crate::state::migration::hide_raining_on_every_key(&mut positions);
    }
    // 정렬은 화해가 끝난 목록을 봐야 한다. 고아 모드에서 살아난 탭도 순서에 들어간다
    let tab_order = preset
        .tab_order
        .take()
        .map(|order| normalize_tab_order(&order, &custom_tabs))
        .unwrap_or_else(|| legacy_tab_order(&custom_tabs));
    let bar_count = normalize_bar_count(
        preset.bar_count.unwrap_or_else(default_bar_count),
        &tab_order,
    );

    // 탭별 노트 설정 복원 (없으면 빈 맵으로 초기화 → 전역 폴백)
    let mut tab_note_overrides = preset.tab_note_overrides.unwrap_or_default();
    for tab in tab_note_overrides.values_mut() {
        tab.migrate_fade_position();
    }

    let settings_patch = SettingsPatchInput {
        background_color: Some(resolved_settings.background_color),
        note_settings: Some(note_patch),
        note_effect: Some(resolved_settings.note_effect),
        laboratory_enabled: Some(resolved_settings.laboratory_enabled),
        use_custom_css: Some(css_use),
        custom_css: Some(CustomCssPatch {
            path: Some(custom_css.path.clone()),
            content: Some(custom_css.content.clone()),
        }),
        font_settings,
        use_custom_js: Some(js_use),
        custom_js: Some(CustomJsPatch {
            path: Some(custom_js.path.clone()),
            content: Some(custom_js.content.clone()),
            plugins: Some(custom_js.plugins.clone()),
        }),
        ..SettingsPatchInput::default()
    };
    let ticket = issue_mutation_ticket(app)?;
    let admission = state.admit_frontend_history_mutation(window_label)?;
    ticket.run(move || {
        state.ensure_mutation_allowed().map_err(CommandError::msg)?;
        let css_operation_guard = state.lock_css_operation();
        let previous_css_state = state.store.snapshot();
        let owner = match &purpose {
            FullPresetLoad::File => None,
            FullPresetLoad::Profile { owner } => Some(owner.clone()),
        };
        let updater =
            move |store: &mut AppStoreData| -> Result<_, crate::errors::EditorCommitError> {
                let previous_tab_css_overrides = store.tab_css_overrides.clone();
                let selected_key_type = choose_selected_key_type(
                    requested_selected_key_type,
                    &keys,
                    store.selected_key_type.clone(),
                );
                store.keys = keys;
                store.key_positions = positions;
                store.stat_positions = stat_positions;
                store.graph_positions = graph_positions;
                store.knob_positions = knob_positions;
                store.sprite_positions = sprite_positions;
                store.custom_tabs = custom_tabs;
                store.tab_order = tab_order;
                store.bar_count = bar_count;
                store.selected_viewer_tabs = resolve_selected_viewer_tabs(
                    &store.custom_tabs,
                    requested_selected_viewer_tabs,
                    &selected_key_type,
                );
                store.selected_key_type = selected_key_type;
                validate_history_restore_metadata(
                    &crate::models::EditorDocumentV1::from_store(store),
                    &store.custom_tabs,
                    &store.tab_order,
                    &store.selected_key_type,
                )?;
                store.tab_note_overrides = tab_note_overrides;
                store.layer_groups = preset_layer_groups;
                if let Some(tab_css_overrides) = preset_tab_css_overrides {
                    store.tab_css_overrides = tab_css_overrides;
                }
                rekey_full_preset_elements(store);
                crate::state::migration::clear_dangling_group_ids(store);
                if let Some(owner) = owner {
                    store.key_viewers_owner = Some(owner);
                }
                // Counts of keys the profile no longer has are dropped with the commit.
                for (mode, counts) in returning_counts.into_iter().flatten() {
                    store.key_counters.insert(mode, counts);
                }
                let diff = apply_patch_to_store(store, &settings_patch)
                    .map_err(crate::services::settings::settings_patch_validation_error)?;
                Ok((
                    diff,
                    previous_tab_css_overrides,
                    store.custom_tabs.clone(),
                    store.tab_order.clone(),
                    store.bar_count,
                    store.tab_note_overrides.clone(),
                    store.tab_css_overrides.clone(),
                    store.selected_viewer_tabs.clone(),
                ))
            };
        let (transaction, _) = match purpose {
            FullPresetLoad::File => state
                .commit_preset_editor_transaction_preserving_runtime_counters(
                    app,
                    EditorCommitOrigin::LegacyAdapter("preset_load".to_string()),
                    FULL_PRESET_FIELDS,
                    admission,
                    updater,
                )?,
            // Without a history scope the commit drops the undo history.
            FullPresetLoad::Profile { .. } => state
                .commit_legacy_editor_transaction_preserving_runtime_counters(
                    app,
                    EditorCommitOrigin::LegacyAdapter("profile_key_viewers".to_string()),
                    FULL_PRESET_FIELDS,
                    admission,
                    updater,
                )?,
        };
        if !transaction
            .change
            .result
            .changed_fields
            .contains(&EditorField::Keys)
        {
            state.apply_committed_editor_keys_without_counters(
                transaction.change.runtime_publication_generation,
                &transaction.change.document.keys,
                &transaction.change.selected_key_type,
            );
        }
        let current_css_state = state.store.snapshot();
        authorize_committed_preset_css_paths(state, &current_css_state, &imported_css_paths);
        state.resync_global_css_watcher(&previous_css_state, &current_css_state);
        sync_tab_css_runtime(state, app, &transaction.value.1, &transaction.value.6);
        drop(css_operation_guard);
        publish_editor_change_after_key_runtime(state, app, &transaction.change);
        state.obs_broadcast_counters();

        let history_status = transaction.change.history_status.clone();
        let (
            diff,
            _,
            custom_tabs,
            tab_order,
            bar_count,
            tab_note_overrides,
            tab_css_overrides,
            selected_viewer_tabs,
        ) = transaction.value;
        let selected_key_type = transaction.change.selected_key_type.clone();
        let keys = transaction.change.document.keys;
        let positions = transaction.change.document.key_positions;
        let stat_positions = transaction.change.document.stat_positions;
        let graph_positions = transaction.change.document.graph_positions;
        let knob_positions = transaction.change.document.knob_positions;
        let sprite_positions = transaction.change.document.sprite_positions;
        let layer_groups = transaction.change.document.layer_groups;

        if let Err(error) = state.emit_settings_changed(&diff, app) {
            log::error!("[Preset] failed to publish settings change: {error:#}");
        }
        emit_best_effort(app, "layerGroups:changed", &layer_groups);
        // 프리셋 데이터를 단일 이벤트로 원자적 전달
        emit_best_effort(
            app,
            "preset:snapshot",
            &super::PresetSnapshot {
                keys,
                positions,
                stat_positions,
                graph_positions,
                knob_positions,
                sprite_positions,
                custom_tabs,
                selected_viewer_tabs,
                tab_order,
                bar_count,
                selected_key_type,
                tab_note_overrides,
                tab_css_overrides,
            },
        );
        emit_best_effort(app, "css:use", &serde_json::json!({ "enabled": css_use }));
        emit_best_effort(app, "css:content", &custom_css);
        emit_best_effort(app, "js:use", &serde_json::json!({ "enabled": js_use }));
        emit_best_effort(app, "js:content", &custom_js);

        // OBS 브릿지: 프리셋 로드 시 전체 스냅샷 재전송
        state.refresh_obs_snapshot();
        crate::services::native_viewers::notify_if_changed(app, &surfaces_before);
        if let Some(status) = history_status.as_ref() {
            emit_best_effort(app, "history:status", status);
        }
        Ok(PresetOperationResult {
            success: true,
            error: None,
        })
    })
}

#[tauri::command]
pub async fn preset_load_tab(
    app: AppHandle,
    window: WebviewWindow,
    tab_id: Option<String>,
) -> CmdResult<PresetOperationResult> {
    let picked = parented_file_dialog(&window, "ElementNote Preset", &["json"])
        .pick_file()
        .await;

    let Some(file) = picked else {
        return Ok(PresetOperationResult {
            success: false,
            error: None,
        });
    };
    let path = file.path().to_path_buf();
    let window_label = window.label().to_string();
    run_blocking(app, move |app, state| {
        preset_load_tab_from_path(app, state, &window_label, path, tab_id)
    })
    .await
}

/// Loads a preset into one key viewer: the one named by `tab_id`, or the one
/// being edited.
fn preset_load_tab_from_path(
    app: &AppHandle,
    state: &AppState,
    window_label: &str,
    path: PathBuf,
    tab_id: Option<String>,
) -> CmdResult<PresetOperationResult> {
    state.ensure_mutation_allowed().map_err(CommandError::msg)?;
    let surfaces_before = state
        .store
        .with_state(crate::services::native_viewers::surface_signature);
    let preset = read_preset_file(&path)?;

    let PresetFile {
        keys,
        key_positions,
        stat_positions,
        graph_positions,
        knob_positions,
        sprite_positions,
        selected_key_type,
        tab_note_overrides,
        layer_groups,
        tab_css_overrides,
        font_settings,
        embedded_local_fonts,
        embedded_local_images,
        embedded_local_sounds,
        ..
    } = preset;

    let (current_tab_id, existing_font_settings) = state.store.with_state(|store| {
        let target = match tab_id {
            Some(id) if store.keys.contains_key(&id) => Ok(id),
            Some(_) => Err(CommandError::msg("tab-not-found")),
            None => Ok(store.selected_key_type.clone()),
        };
        (target, store.font_settings.clone())
    });
    let current_tab_id = current_tab_id?;

    let mut imported_keys = keys.unwrap_or_default();
    normalize_key_mappings(&mut imported_keys);
    let source_tab_id = choose_tab_preset_source_tab(
        &imported_keys,
        selected_key_type.as_deref(),
        &current_tab_id,
    )?;
    let mut src_keys = imported_keys
        .get(&source_tab_id)
        .cloned()
        .ok_or_else(|| CommandError::msg("invalid-tab-preset"))?;

    let imported_key_positions = key_positions.unwrap_or_default();
    let mut src_key_positions: KeyPositions = HashMap::new();
    if let Some(v) = imported_key_positions.get(&source_tab_id) {
        src_key_positions.insert(current_tab_id.clone(), v.clone());
    }

    let mut src_stat_positions =
        select_tab_preset_elements(stat_positions.as_ref(), &source_tab_id, &current_tab_id);
    let mut src_graph_positions =
        select_tab_preset_elements(graph_positions.as_ref(), &source_tab_id, &current_tab_id);
    let mut src_knob_positions =
        select_tab_preset_elements(knob_positions.as_ref(), &source_tab_id, &current_tab_id);
    let mut src_sprite_positions =
        select_tab_preset_elements(sprite_positions.as_ref(), &source_tab_id, &current_tab_id);

    migrate_legacy_ghost_keys(&mut src_key_positions);
    let mut src_key_mappings = KeyMappings::from([(current_tab_id.clone(), src_keys)]);
    fold_stacked_ghost_keys(&mut src_key_mappings, &mut src_key_positions);
    src_keys = src_key_mappings.remove(&current_tab_id).unwrap_or_default();

    let has_tab_note_overrides = tab_note_overrides.is_some();
    let mut imported_tab_note_overrides = tab_note_overrides.unwrap_or_default();
    for tab in imported_tab_note_overrides.values_mut() {
        tab.migrate_fade_position();
    }

    // 내장 에셋 복원
    restore_preset_local_images(
        app,
        &mut src_key_positions,
        &mut src_stat_positions,
        &mut src_graph_positions,
        &mut src_knob_positions,
        &mut src_sprite_positions,
        embedded_local_images.as_deref(),
    )?;
    restore_preset_local_sounds(
        app,
        &mut src_key_positions,
        &mut src_stat_positions,
        &mut src_graph_positions,
        &mut src_knob_positions,
        embedded_local_sounds.as_deref(),
    )?;

    let imported_key_positions = src_key_positions.remove(&current_tab_id);
    let imported_stat_positions = src_stat_positions.remove(&current_tab_id);
    let imported_graph_positions = src_graph_positions.remove(&current_tab_id);
    let imported_knob_positions = src_knob_positions.remove(&current_tab_id);
    let imported_sprite_positions = src_sprite_positions.remove(&current_tab_id);
    let imported_override = imported_tab_note_overrides.get(&source_tab_id).cloned();
    let imported_groups =
        layer_groups.map(|groups| groups.get(&source_tab_id).cloned().unwrap_or_default());
    let imported_tab_css = tab_css_overrides.map(|overrides| {
        overrides.get(&source_tab_id).cloned().map(|mut css| {
            normalize_imported_tab_css(&mut css, "preset_load_tab");
            css
        })
    });
    let imported_css_paths = ImportedCssPaths {
        global: None,
        tabs: imported_tab_css
            .as_ref()
            .and_then(|css| css.as_ref())
            .and_then(|css| css.path.clone())
            .into_iter()
            .collect(),
    };

    // 프리셋에 담긴 폰트를 현재 폰트 목록에 병합 (탭 로드는 전역 설정을 덮지 않음)
    let prepared_font_settings = if let Some(imported_fonts) = font_settings {
        prepare_tab_preset_fonts(&existing_font_settings, imported_fonts, |filtered_fonts| {
            restore_preset_local_fonts(app, filtered_fonts, embedded_local_fonts.as_deref())
        })?
    } else {
        None
    };

    let ticket = issue_mutation_ticket(app)?;
    let admission = state.admit_frontend_history_mutation(window_label)?;
    ticket.run(move || {
        state.ensure_mutation_allowed().map_err(CommandError::msg)?;
        let css_operation_guard = state.lock_css_operation();
        let (transaction, _) = state.commit_preset_editor_transaction_preserving_runtime_counters(
            app,
            EditorCommitOrigin::LegacyAdapter("preset_load_tab".to_string()),
            &[
                EditorField::Keys,
                EditorField::KeyPositions,
                EditorField::StatPositions,
                EditorField::GraphPositions,
                EditorField::KnobPositions,
                EditorField::SpritePositions,
                EditorField::LayerGroups,
            ],
            admission,
            move |store| {
                let previous_tab_css_overrides = store.tab_css_overrides.clone();
                let key_positions_written = imported_key_positions.is_some();
                let stat_positions_written = imported_stat_positions.is_some();
                let graph_positions_written = imported_graph_positions.is_some();
                let knob_positions_written = imported_knob_positions.is_some();
                let sprite_positions_written = imported_sprite_positions.is_some();
                merge_tab_preset_key_pair(store, &current_tab_id, src_keys, imported_key_positions);
                if let Some(positions) = imported_stat_positions {
                    store
                        .stat_positions
                        .insert(current_tab_id.clone(), positions);
                }
                if let Some(positions) = imported_graph_positions {
                    store
                        .graph_positions
                        .insert(current_tab_id.clone(), positions);
                }
                if let Some(positions) = imported_knob_positions {
                    store
                        .knob_positions
                        .insert(current_tab_id.clone(), positions);
                }
                if let Some(positions) = imported_sprite_positions {
                    store
                        .sprite_positions
                        .insert(current_tab_id.clone(), positions);
                }
                rekey_tab_preset_elements(
                    store,
                    &current_tab_id,
                    key_positions_written,
                    stat_positions_written,
                    graph_positions_written,
                    knob_positions_written,
                    sprite_positions_written,
                );
                apply_tab_note_override(
                    store,
                    &current_tab_id,
                    has_tab_note_overrides,
                    imported_override,
                );
                if let Some(groups) = imported_groups {
                    store.layer_groups.insert(current_tab_id.clone(), groups);
                }
                if let Some(css) = imported_tab_css {
                    if let Some(css) = css {
                        store.tab_css_overrides.insert(current_tab_id.clone(), css);
                    } else {
                        store.tab_css_overrides.remove(&current_tab_id);
                    }
                }

                let settings_diff = prepared_font_settings
                    .and_then(|prepared| {
                        merge_prepared_tab_preset_fonts(&store.font_settings, prepared)
                    })
                    .map(|font_settings| {
                        apply_patch_to_store(
                            store,
                            &SettingsPatchInput {
                                font_settings: Some(font_settings),
                                ..SettingsPatchInput::default()
                            },
                        )
                    })
                    .transpose()
                    .map_err(crate::services::settings::settings_patch_validation_error)?;
                crate::state::migration::clear_dangling_group_ids(store);
                Ok((
                    settings_diff,
                    previous_tab_css_overrides,
                    store.tab_note_overrides.clone(),
                    store.tab_css_overrides.clone(),
                ))
            },
        )?;
        if !transaction
            .change
            .result
            .changed_fields
            .contains(&EditorField::Keys)
        {
            state.apply_committed_editor_keys_without_counters(
                transaction.change.runtime_publication_generation,
                &transaction.change.document.keys,
                &transaction.change.selected_key_type,
            );
        }
        authorize_committed_preset_css_paths(state, &state.store.snapshot(), &imported_css_paths);
        sync_tab_css_runtime(state, app, &transaction.value.1, &transaction.value.3);
        drop(css_operation_guard);
        publish_editor_change_after_key_runtime(state, app, &transaction.change);
        state.obs_broadcast_counters();
        let history_status = transaction.change.history_status.clone();
        let (settings_diff, _, full_tab_note_overrides, _) = transaction.value;
        let full_keys = transaction.change.document.keys;
        let full_positions = transaction.change.document.key_positions;
        let full_stat_positions = transaction.change.document.stat_positions;
        let full_graph_positions = transaction.change.document.graph_positions;
        let full_knob_positions = transaction.change.document.knob_positions;
        let full_sprite_positions = transaction.change.document.sprite_positions;
        let full_layer_groups = transaction.change.document.layer_groups;

        if let Some(diff) = settings_diff.as_ref() {
            if let Err(error) = state.emit_settings_changed(diff, app) {
                log::error!("[Preset] failed to publish tab preset settings: {error:#}");
            }
        }

        emit_best_effort(app, "layerGroups:changed", &full_layer_groups);
        emit_best_effort(app, "keys:changed", &full_keys);
        emit_best_effort(app, "positions:changed", &full_positions);
        emit_best_effort(app, "statPositions:changed", &full_stat_positions);
        emit_best_effort(app, "graphPositions:changed", &full_graph_positions);
        emit_best_effort(app, "knobPositions:changed", &full_knob_positions);
        emit_best_effort(app, "spritePositions:changed", &full_sprite_positions);
        emit_best_effort(app, "tabNote:changed_all", &full_tab_note_overrides);

        // OBS 브릿지: 탭 프리셋 로드 시 전체 스냅샷 재전송
        state.refresh_obs_snapshot();
        crate::services::native_viewers::notify_if_changed(app, &surfaces_before);
        if let Some(status) = history_status.as_ref() {
            emit_best_effort(app, "history:status", status);
        }
        Ok(PresetOperationResult {
            success: true,
            error: None,
        })
    })
}

fn sync_tab_css_runtime(
    state: &AppState,
    app: &AppHandle,
    previous: &TabCssOverrides,
    current: &TabCssOverrides,
) {
    let tab_ids: BTreeSet<String> = previous.keys().chain(current.keys()).cloned().collect();

    for tab_id in tab_ids {
        if previous.get(&tab_id) == current.get(&tab_id) {
            continue;
        }

        state.unwatch_tab_css(&tab_id);
        let css = current.get(&tab_id).cloned();
        if let Some(tab_css) = css.as_ref() {
            if tab_css.enabled {
                if let Some(path) = tab_css.path.as_deref() {
                    if let Err(error) = state.watch_tab_css(path, &tab_id) {
                        log::warn!("[Preset] 탭 CSS 감시 시작 실패 (tab={tab_id}): {error}");
                    }
                }
            }
        }

        emit_best_effort(
            app,
            "tabCss:changed",
            &TabCssResponse {
                tab_id: tab_id.clone(),
                css,
            },
        );
    }
}

fn authorize_committed_preset_css_paths(
    state: &AppState,
    committed: &AppStoreData,
    imported: &ImportedCssPaths,
) {
    for path in committed_preset_css_paths(committed, imported) {
        state.authorize_css_path(&path);
    }
}

fn committed_preset_css_paths(
    committed: &AppStoreData,
    imported: &ImportedCssPaths,
) -> Vec<String> {
    let mut paths = BTreeSet::new();
    if let Some(path) = imported
        .global
        .as_ref()
        .filter(|path| committed.custom_css.path.as_ref() == Some(path))
    {
        paths.insert(path.clone());
    }
    for path in &imported.tabs {
        if committed
            .tab_css_overrides
            .values()
            .any(|css| css.path.as_ref() == Some(path))
        {
            paths.insert(path.clone());
        }
    }
    paths.into_iter().collect()
}

fn normalize_imported_custom_css(css: &mut CustomCss, operation: &str) {
    let Some(path) = css.path.clone() else {
        return;
    };
    match validate_css_path(Path::new(&path)) {
        Ok(loaded) => css.path = Some(loaded.canonical_path),
        Err(error) => {
            log::warn!(
                "[{operation}] Dropped invalid global CSS path code={} path={} detail={}",
                error.code.as_str(),
                path,
                error.detail
            );
            css.path = None;
        }
    }
}

fn normalize_imported_tab_css(css: &mut TabCss, operation: &str) {
    let Some(path) = css.path.clone() else {
        return;
    };
    match validate_css_path(Path::new(&path)) {
        Ok(loaded) => css.path = Some(loaded.canonical_path),
        Err(error) => {
            log::warn!(
                "[{operation}] Dropped invalid tab CSS path code={} path={} detail={}",
                error.code.as_str(),
                path,
                error.detail
            );
            css.path = None;
        }
    }
}

fn normalize_imported_tab_css_overrides(
    mut overrides: TabCssOverrides,
    operation: &str,
) -> TabCssOverrides {
    for css in overrides.values_mut() {
        normalize_imported_tab_css(css, operation);
    }
    overrides
}

/// 탭 프리셋의 요소 컬렉션 하나를 대상 탭 키로 옮긴다. 컬렉션이 있는데 원본 탭 항목이
/// 없으면 "요소 없음"이라 빈 목록을 넣어 기존 요소를 지운다 - 없으면 남는다.
/// 컬렉션 자체가 없는 옛 프리셋만 기존 요소를 그대로 둔다
fn select_tab_preset_elements<T: Clone>(
    collection: Option<&HashMap<String, Vec<T>>>,
    source_tab_id: &str,
    current_tab_id: &str,
) -> HashMap<String, Vec<T>> {
    let mut selected = HashMap::new();
    if let Some(collection) = collection {
        selected.insert(
            current_tab_id.to_string(),
            collection.get(source_tab_id).cloned().unwrap_or_default(),
        );
    }
    selected
}

fn choose_tab_preset_source_tab(
    keys: &KeyMappings,
    selected_key_type: Option<&str>,
    current_tab_id: &str,
) -> CmdResult<String> {
    if keys.is_empty() {
        return Err(CommandError::msg("invalid-tab-preset"));
    }

    if keys.contains_key(current_tab_id) {
        return Ok(current_tab_id.to_string());
    }

    if let Some(selected) = selected_key_type {
        if keys.contains_key(selected) {
            return Ok(selected.to_string());
        }
    }

    if keys.len() == 1 {
        if let Some(only) = keys.keys().next() {
            return Ok(only.clone());
        }
    }

    Err(CommandError::msg("tab-preset-ambiguous-source"))
}

fn align_imported_key_pair(keys: &mut Vec<KeySlot>, positions: &mut Vec<KeyPosition>) {
    if keys.len() < positions.len() {
        keys.resize(positions.len(), KeySlot::default());
    } else if positions.len() < keys.len() {
        positions.resize(keys.len(), KeyPosition::default());
    }
}

fn align_imported_key_collections(keys: &mut KeyMappings, positions: &mut KeyPositions) {
    let modes = keys
        .keys()
        .chain(positions.keys())
        .cloned()
        .collect::<BTreeSet<_>>();
    for mode in modes {
        let mode_keys = keys.entry(mode.clone()).or_default();
        let mode_positions = positions.entry(mode).or_default();
        align_imported_key_pair(mode_keys, mode_positions);
    }
}

fn rekey_full_preset_elements(store: &mut AppStoreData) {
    crate::state::native_element_id::rekey_store_element_ids(store);
}

fn rekey_tab_preset_elements(
    store: &mut AppStoreData,
    tab_id: &str,
    key_positions_written: bool,
    stat_positions_written: bool,
    graph_positions_written: bool,
    knob_positions_written: bool,
    sprite_positions_written: bool,
) {
    crate::state::native_element_id::rekey_mode_element_ids_for_collections(
        store,
        tab_id,
        key_positions_written,
        stat_positions_written,
        graph_positions_written,
        knob_positions_written,
        sprite_positions_written,
    );
    // 프리셋이 위치를 주지 않은 컬렉션은 기존 요소가 값 그대로 남는다 -
    // 신원을 회전시키지 않고 정렬이 덧붙인 빈 항목만 채운다
    crate::state::native_element_id::backfill_mode_element_ids_for_collections(
        store,
        tab_id,
        !key_positions_written,
        !stat_positions_written,
        !graph_positions_written,
        !knob_positions_written,
        !sprite_positions_written,
    );
}

fn merge_tab_preset_key_pair(
    store: &mut AppStoreData,
    current_tab_id: &str,
    mut keys: Vec<KeySlot>,
    imported_positions: Option<Vec<KeyPosition>>,
) {
    let mut positions = imported_positions.unwrap_or_else(|| {
        store
            .key_positions
            .get(current_tab_id)
            .cloned()
            .unwrap_or_default()
    });
    align_imported_key_pair(&mut keys, &mut positions);
    store.keys.insert(current_tab_id.to_string(), keys);
    store
        .key_positions
        .insert(current_tab_id.to_string(), positions);
}

fn synthesize_custom_tabs(keys: &KeyMappings) -> Vec<crate::models::CustomTab> {
    let mut custom_ids = keys
        .keys()
        .filter(|key| !super::BUILTIN_TAB_IDS.contains(&key.as_str()))
        .cloned()
        .collect::<Vec<_>>();
    custom_ids.sort();
    custom_ids
        .into_iter()
        .enumerate()
        .map(|(index, id)| crate::models::CustomTab {
            viewer_kind: crate::models::KeyViewerKind::Hand,
            id,
            name: format!("Custom {}", index + 1),
        })
        .collect()
}

fn migrate_legacy_preset_tabs(preset: &mut PresetFile) {
    // The old built-in IDs are removed when ElementNote reloads its store.
    // Give imported layouts persistent custom tab IDs and move every per-tab field.
    let mut migrated = Vec::new();

    for old_id in super::BUILTIN_TAB_IDS {
        if !preset_has_tab_id(preset, old_id) {
            continue;
        }

        // New custom tabs already in the preset retain their IDs.
        let base_id = format!("legacy-{old_id}");
        let mut new_id = base_id.clone();
        let mut suffix = 2;
        while preset_has_tab_id(preset, &new_id) {
            new_id = format!("{base_id}-{suffix}");
            suffix += 1;
        }

        let tabs = preset.custom_tabs.get_or_insert_with(|| {
            preset
                .keys
                .as_ref()
                .map(synthesize_custom_tabs)
                .unwrap_or_default()
        });
        if let Some(tab) = tabs.iter_mut().find(|tab| tab.id == old_id) {
            tab.id.clone_from(&new_id);
        } else {
            tabs.push(crate::models::CustomTab {
                id: new_id.clone(),
                name: old_id.replace("key", "K"),
                viewer_kind: KeyViewerKind::Hand,
            });
        }
        rename_preset_tab_entry(&mut preset.keys, old_id, &new_id);
        rename_preset_tab_entry(&mut preset.key_positions, old_id, &new_id);
        rename_preset_tab_entry(&mut preset.stat_positions, old_id, &new_id);
        rename_preset_tab_entry(&mut preset.graph_positions, old_id, &new_id);
        rename_preset_tab_entry(&mut preset.knob_positions, old_id, &new_id);
        rename_preset_tab_entry(&mut preset.sprite_positions, old_id, &new_id);
        rename_preset_tab_entry(&mut preset.layer_groups, old_id, &new_id);
        rename_preset_tab_entry(&mut preset.tab_note_overrides, old_id, &new_id);
        rename_preset_tab_entry(&mut preset.tab_css_overrides, old_id, &new_id);
        rename_preset_tab_entry(&mut preset.key_counters, old_id, &new_id);
        for id in preset
            .tab_order
            .iter_mut()
            .flatten()
            .chain(preset.selected_key_type.iter_mut())
            .chain(
                preset
                    .selected_viewer_tabs
                    .iter_mut()
                    .flat_map(|tabs| [&mut tabs.hand, &mut tabs.foot]),
            )
        {
            if *id == old_id {
                id.clone_from(&new_id);
            }
        }
        migrated.push(new_id);
    }
    let (false, Some(tabs)) = (migrated.is_empty(), preset.custom_tabs.as_mut()) else {
        return;
    };
    // DM Note listed its built-in layouts before custom tabs; a saved order wins.
    let order = preset.tab_order.as_ref().unwrap_or(&migrated);
    tabs.sort_by_key(|tab| {
        order
            .iter()
            .position(|id| *id == tab.id)
            .unwrap_or(usize::MAX)
    });
}

fn preset_has_tab_id(preset: &PresetFile, id: &str) -> bool {
    fn contains<T>(map: &Option<HashMap<String, T>>, id: &str) -> bool {
        map.as_ref().is_some_and(|map| map.contains_key(id))
    }
    preset
        .custom_tabs
        .as_ref()
        .is_some_and(|tabs| tabs.iter().any(|tab| tab.id == id))
        || contains(&preset.keys, id)
        || contains(&preset.key_positions, id)
        || contains(&preset.stat_positions, id)
        || contains(&preset.graph_positions, id)
        || contains(&preset.knob_positions, id)
        || contains(&preset.sprite_positions, id)
        || contains(&preset.layer_groups, id)
        || contains(&preset.tab_note_overrides, id)
        || contains(&preset.tab_css_overrides, id)
        || contains(&preset.key_counters, id)
}

fn rename_preset_tab_entry<T>(
    entries: &mut Option<HashMap<String, T>>,
    old_id: &str,
    new_id: &str,
) {
    if let Some(entries) = entries {
        if let Some(entry) = entries.remove(old_id) {
            entries.insert(new_id.to_string(), entry);
        }
    }
}

fn ensure_preset_viewer_tabs(tabs: &mut Vec<crate::models::CustomTab>, language: &str) {
    for mut fallback in default_viewer_tabs(language) {
        if tabs
            .iter()
            .any(|tab| tab.viewer_kind == fallback.viewer_kind)
        {
            continue;
        }
        let base_id = fallback.id.clone();
        let mut suffix = 2;
        while tabs.iter().any(|tab| tab.id == fallback.id) {
            fallback.id = format!("{base_id}-{suffix}");
            suffix += 1;
        }
        tabs.push(fallback);
    }
}

fn resolve_selected_viewer_tabs(
    tabs: &[crate::models::CustomTab],
    requested: SelectedViewerTabs,
    selected_key_type: &str,
) -> SelectedViewerTabs {
    let selected_for_kind = |kind, preferred: &str| {
        tabs.iter()
            .find(|tab| tab.viewer_kind == kind && tab.id == selected_key_type)
            .or_else(|| {
                tabs.iter()
                    .find(|tab| tab.viewer_kind == kind && tab.id == preferred)
            })
            .or_else(|| tabs.iter().find(|tab| tab.viewer_kind == kind))
            .expect("both viewer kinds must have a tab")
            .id
            .clone()
    };
    SelectedViewerTabs {
        hand: selected_for_kind(KeyViewerKind::Hand, &requested.hand),
        foot: selected_for_kind(KeyViewerKind::Foot, &requested.foot),
    }
}

fn choose_selected_key_type(
    requested: Option<String>,
    keys: &KeyMappings,
    fallback: String,
) -> String {
    if let Some(req) = requested {
        if keys.contains_key(&req) {
            return req;
        }
    }
    if keys.contains_key(&fallback) {
        return fallback;
    }
    if keys.contains_key("hand-default") {
        return "hand-default".to_string();
    }
    keys.keys()
        .min()
        .cloned()
        .unwrap_or_else(|| "hand-default".to_string())
}

fn apply_tab_note_override(
    store: &mut AppStoreData,
    tab_id: &str,
    field_present: bool,
    imported: Option<TabNoteSettings>,
) {
    if !field_present {
        return;
    }
    if let Some(settings) = imported {
        store
            .tab_note_overrides
            .insert(tab_id.to_string(), settings);
    } else {
        store.tab_note_overrides.remove(tab_id);
    }
}

fn resolve_full_preset_layer_groups(
    imported: Option<LayerGroups>,
    keys: &KeyMappings,
) -> LayerGroups {
    imported.unwrap_or_else(|| {
        keys.keys()
            .cloned()
            .map(|mode| (mode, Vec::new()))
            .collect()
    })
}

#[cfg(test)]
mod tests;
