import { useCallback, useEffect, useId, useState } from 'react';
import { useTranslation } from '@contexts/useTranslation';
import { useSettingsStore } from '@stores/useSettingsStore';
import Toggle from '@components/main/common/Toggle';
import { PluginDataDeleteModal } from '@components/main/Modal/content/dialogs/PluginDataDeleteModal';
import { extractPluginId } from '@utils/plugin/pluginUtils';
import type {
  CustomCssHistoryEntry,
  JsLoadResult,
  JsReloadResult,
} from '@src/types/plugin/api';
import type { JsPlugin } from '@src/types/plugin/js';
import { cssLoadErrorKey, describeFilePath } from './addOnFiles';

type ShowAlert = (msg: string, confirmText?: string) => void;

interface PluginError {
  path?: string;
  error: string;
}

const formatPluginErrors = (errors: PluginError[] = []): string =>
  errors.map((item) => `${item.path ?? 'unknown'}: ${item.error}`).join('\n');

/**
 * Add-ons: styles (CSS) and plugins (JS), each a switch above a card that
 * holds its files. Everything is done here; there is no page or dialog to
 * open. Picking or adding a file while its switch is off turns it on.
 */
export function AddOnsSettings({ showAlert }: { showAlert: ShowAlert }) {
  return (
    <>
      <StyleFiles showAlert={showAlert} />
      <PluginFiles showAlert={showAlert} />
    </>
  );
}

function AddOnHead({
  id,
  title,
  on,
  onToggle,
}: {
  id: string;
  title: string;
  on: boolean;
  onToggle: (next: boolean) => void;
}) {
  return (
    <div className="en-addon-head">
      <h3 id={id}>{title}</h3>
      <Toggle checked={on} ariaLabel={title} onChange={onToggle} />
    </div>
  );
}

function FileCopy({ path, note }: { path: string; note?: string }) {
  const { name, folder } = describeFilePath(path);
  return (
    <span className="en-addon-copy">
      <span className="en-addon-name">{name}</span>
      {(note || folder) && (
        <span className="en-addon-folder" data-warning={note ? '' : undefined}>
          {note || folder}
        </span>
      )}
    </span>
  );
}

function StyleFiles({ showAlert }: { showAlert: ShowAlert }) {
  const { t } = useTranslation();
  const titleId = useId();
  const {
    useCustomCSS,
    customCSSPath,
    setUseCustomCSS,
    setCustomCSSContent,
    setCustomCSSPath,
  } = useSettingsStore();
  const [files, setFiles] = useState<CustomCssHistoryEntry[]>([]);
  const [busy, setBusy] = useState(false);

  const refresh = useCallback(async () => {
    try {
      setFiles(await window.api.css.history.list());
    } catch (error) {
      console.error('Failed to list CSS files', error);
    }
  }, []);

  // A file chosen elsewhere (a preset, the per-tab CSS) shows up here too.
  useEffect(() => {
    void refresh();
  }, [refresh, customCSSPath]);

  const setOn = async (next: boolean): Promise<boolean> => {
    setUseCustomCSS(next);
    try {
      await window.api.css.toggle(next);
      return true;
    } catch (error) {
      console.error('Failed to toggle custom CSS', error);
      setUseCustomCSS(!next);
      showAlert(t('settingsWorkspace.changeFailed'));
      return false;
    }
  };

  const run = async (task: () => Promise<void>) => {
    if (busy) return;
    setBusy(true);
    try {
      await task();
    } finally {
      setBusy(false);
    }
  };

  const choose = (path: string) =>
    run(async () => {
      if (path !== customCSSPath) {
        const result = await window.api.css.history.activate(path);
        if (!result.success || !result.css) {
          showAlert(result.error ?? t('settingsWorkspace.cssUnreadable'));
          await refresh();
          return;
        }
        setCustomCSSContent(result.css.content);
        setCustomCSSPath(result.css.path ?? path);
      }
      if (!useCustomCSS) await setOn(true);
      await refresh();
    });

  const load = () =>
    run(async () => {
      try {
        const result = await window.api.css.load();
        // Closing the file window is not a failure.
        if (!result.success) {
          if (result.error) showAlert(t(cssLoadErrorKey(result.error)));
          return;
        }
        if (result.content !== undefined) setCustomCSSContent(result.content);
        if (result.path) setCustomCSSPath(result.path);
        if (!useCustomCSS) await setOn(true);
        await refresh();
      } catch (error) {
        console.error('Failed to load custom CSS', error);
        showAlert(t('settingsWorkspace.cssUnreadable'));
      }
    });

  const forget = (path: string) =>
    run(async () => {
      await window.api.css.history.remove(path);
      await refresh();
    });

  const title = t('settingsWorkspace.css');
  return (
    <section className="en-addon" data-addon="css">
      <AddOnHead
        id={titleId}
        title={title}
        on={useCustomCSS}
        onToggle={(next) => void setOn(next)}
      />
      <div
        className="en-addon-card"
        role="radiogroup"
        aria-labelledby={titleId}
        data-off={!useCustomCSS || undefined}
        aria-busy={busy || undefined}
      >
        {files.map((file) => {
          const chosen = file.path === customCSSPath;
          const note =
            file.status === 'missing'
              ? t('settingsWorkspace.fileMissing')
              : file.status === 'invalid' || file.status === 'tooLarge'
                ? t('settingsWorkspace.fileUnusable')
                : undefined;
          return (
            <div className="en-addon-row" key={file.path}>
              <button
                type="button"
                role="radio"
                aria-checked={chosen}
                className="en-addon-hit"
                title={file.path}
                onClick={() => void choose(file.path)}
              >
                <span className="en-addon-radio" aria-hidden="true" />
                <FileCopy path={file.path} note={note} />
              </button>
              {!chosen && (
                <button
                  type="button"
                  className="en-addon-remove"
                  aria-label={t('settingsWorkspace.forgetFile')}
                  title={t('settingsWorkspace.forgetFile')}
                  onClick={() => void forget(file.path)}
                >
                  <CrossIcon />
                </button>
              )}
            </div>
          );
        })}
        <div className="en-addon-foot">
          <button
            type="button"
            className="en-addon-add"
            onClick={() => void load()}
          >
            <span className="en-addon-add-icon">
              <PlusIcon />
            </span>
            {t('settings.loadCss')}
          </button>
        </div>
      </div>
    </section>
  );
}

interface PluginToDelete {
  id: string;
  name: string;
  namespace: string;
}

function PluginFiles({ showAlert }: { showAlert: ShowAlert }) {
  const { t } = useTranslation();
  const titleId = useId();
  const { useCustomJS, setUseCustomJS, jsPlugins } = useSettingsStore();
  const [pendingId, setPendingId] = useState<string | null>(null);
  const [isAdding, setIsAdding] = useState(false);
  const [isReloading, setIsReloading] = useState(false);
  const [toDelete, setToDelete] = useState<PluginToDelete | null>(null);

  const setOn = async (next: boolean): Promise<boolean> => {
    setUseCustomJS(next);
    try {
      await window.api.js.toggle(next);
      return true;
    } catch (error) {
      console.error('Failed to toggle custom JS', error);
      setUseCustomJS(!next);
      showAlert(t('settingsWorkspace.changeFailed'));
      return false;
    }
  };

  const add = async () => {
    if (isAdding) return;
    setIsAdding(true);
    try {
      const result: JsLoadResult = await window.api.js.load();
      if (!result) return;
      const added = result.added ?? [];
      const errors = result.errors ?? [];
      if (errors.length) {
        showAlert(
          `${
            added.length
              ? t('settings.jsAddPartial', { count: added.length })
              : t('settings.jsAddFailed')
          }\n${formatPluginErrors(errors)}`,
        );
      }
      if (added.length && !useCustomJS) await setOn(true);
    } catch (error) {
      console.error('Failed to add JS plugins', error);
      showAlert(`${t('settings.jsAddFailed')}${error}`);
    } finally {
      setIsAdding(false);
    }
  };

  const reload = async () => {
    if (isReloading) return;
    setIsReloading(true);
    try {
      const result: JsReloadResult = await window.api.js.reload();
      const updated = result.updated ?? [];
      const errors = result.errors ?? [];
      if (errors.length && updated.length) {
        showAlert(
          `${t('settings.jsReloadPartial', { count: updated.length })}\n${formatPluginErrors(errors)}`,
        );
      } else if (errors.length) {
        showAlert(
          `${t('settings.jsReloadFailed')}\n${formatPluginErrors(errors)}`,
        );
      } else if (updated.length) {
        showAlert(t('settings.jsReloadSuccess', { count: updated.length }));
      } else {
        showAlert(t('settings.jsReloadNoChanges'));
      }
    } catch (error) {
      console.error('Failed to reload JS plugins', error);
      showAlert(`${t('settings.jsReloadFailed')}${error}`);
    } finally {
      setIsReloading(false);
    }
  };

  const setPluginOn = async (plugin: JsPlugin, next: boolean) => {
    if (pendingId) return;
    setPendingId(plugin.id);
    try {
      const result = await window.api.js.setPluginEnabled(plugin.id, next);
      if (!result.success) {
        showAlert(t('settings.jsPluginToggleFailed'));
        return;
      }
      if (next && !useCustomJS) await setOn(true);
    } catch (error) {
      console.error('Failed to toggle JS plugin', error);
      showAlert(t('settings.jsPluginToggleFailed'));
    } finally {
      setPendingId(null);
    }
  };

  const remove = async (plugin: JsPlugin, withData: string | null) => {
    setPendingId(plugin.id);
    try {
      // The plugin goes first: its cleanup may still save something, which
      // the data removal after it then takes too.
      const result = await window.api.js.remove(plugin.id);
      if (!result.success) showAlert(t('settings.jsPluginRemoveFailed'));
      if (withData) await window.api.plugin.storage.clearByPrefix(withData);
    } catch (error) {
      console.error('Failed to remove JS plugin', error);
      showAlert(t('settings.jsPluginRemoveFailed'));
    } finally {
      setPendingId(null);
      setToDelete(null);
    }
  };

  const askRemove = async (plugin: JsPlugin) => {
    if (pendingId) return;
    try {
      const namespace = extractPluginId(plugin.content, plugin.name);
      if (await window.api.plugin.storage.hasData(namespace)) {
        setToDelete({ id: plugin.id, name: plugin.name, namespace });
      } else {
        await remove(plugin, null);
      }
    } catch (error) {
      console.error('Failed to check plugin data', error);
      showAlert(t('settings.jsPluginRemoveFailed'));
    }
  };

  const canReload = jsPlugins.some((plugin) => plugin.path);
  const title = t('settingsWorkspace.plugins');
  const deleting = toDelete
    ? jsPlugins.find((plugin) => plugin.id === toDelete.id)
    : undefined;

  return (
    <section className="en-addon" data-addon="js">
      <AddOnHead
        id={titleId}
        title={title}
        on={useCustomJS}
        onToggle={(next) => void setOn(next)}
      />
      <div
        className="en-addon-card"
        role="group"
        aria-labelledby={titleId}
        data-off={!useCustomJS || undefined}
      >
        {jsPlugins.map((plugin) => (
          <div className="en-addon-row" key={plugin.id}>
            <span className="en-addon-hit" title={plugin.path ?? undefined}>
              <span className="en-addon-copy">
                <span className="en-addon-name">{plugin.name}</span>
                {plugin.path && (
                  <span className="en-addon-folder">
                    {describeFilePath(plugin.path).folder}
                  </span>
                )}
              </span>
            </span>
            <button
              type="button"
              className="en-addon-remove"
              aria-label={t('settings.removePlugin')}
              title={t('settings.removePlugin')}
              disabled={pendingId !== null}
              onClick={() => void askRemove(plugin)}
            >
              <CrossIcon />
            </button>
            <Toggle
              checked={plugin.enabled}
              ariaLabel={plugin.name}
              disabled={pendingId !== null}
              onChange={(next) => void setPluginOn(plugin, next)}
            />
          </div>
        ))}
        <div className="en-addon-foot">
          <button
            type="button"
            className="en-addon-add"
            aria-busy={isAdding || undefined}
            onClick={() => void add()}
          >
            <span className="en-addon-add-icon">
              <PlusIcon />
            </span>
            {t('settingsWorkspace.addPlugin')}
          </button>
          {canReload && (
            <button
              type="button"
              className="en-addon-reload"
              aria-busy={isReloading || undefined}
              onClick={() => void reload()}
            >
              <ReloadIcon />
              {t('settingsWorkspace.reloadPlugins')}
            </button>
          )}
        </div>
      </div>
      <p className="en-addon-note">
        <WarningIcon />
        {t('settingsWorkspace.pluginTrust')}
      </p>
      {toDelete && deleting && (
        <PluginDataDeleteModal
          isOpen
          onClose={() => setToDelete(null)}
          onDeleteWithData={() => void remove(deleting, toDelete.namespace)}
          onDeletePluginOnly={() => void remove(deleting, null)}
          pluginName={toDelete.name}
          t={t}
        />
      )}
    </section>
  );
}

const PlusIcon = () => (
  <svg width="14" height="14" viewBox="0 0 14 14" fill="none" aria-hidden>
    <path
      d="M7 2.5v9M2.5 7h9"
      stroke="currentColor"
      strokeWidth="1.7"
      strokeLinecap="round"
    />
  </svg>
);

const CrossIcon = () => (
  <svg width="12" height="12" viewBox="0 0 12 12" fill="none" aria-hidden>
    <path
      d="m3 3 6 6M9 3 3 9"
      stroke="currentColor"
      strokeWidth="1.5"
      strokeLinecap="round"
    />
  </svg>
);

const ReloadIcon = () => (
  <svg width="14" height="14" viewBox="0 0 14 14" fill="none" aria-hidden>
    <path
      d="M11.5 7A4.5 4.5 0 1 1 9.9 3.6M11.5 2v3h-3"
      stroke="currentColor"
      strokeWidth="1.5"
      strokeLinecap="round"
      strokeLinejoin="round"
    />
  </svg>
);

const WarningIcon = () => (
  <svg width="13" height="13" viewBox="0 0 14 14" fill="none" aria-hidden>
    <path
      d="M7 1.8 12.6 11.6H1.4L7 1.8Z"
      stroke="currentColor"
      strokeWidth="1.3"
      strokeLinejoin="round"
    />
    <path
      d="M7 5.6v2.6"
      stroke="currentColor"
      strokeWidth="1.4"
      strokeLinecap="round"
    />
    <circle cx="7" cy="9.9" r="0.75" fill="currentColor" />
  </svg>
);
