import { useEffect, useState } from "react";
import { LANGS, translate, type Lang } from "./i18n";
import { checkUpdate, detectChannel, type UpdateChannel, type UpdateInfo } from "./updater";

type Theme = "dark" | "light";

type Props = {
  lang: Lang;
  theme: Theme;
  version: string;
  cliPath: string;
  autoDownload: boolean;
  onLang: (value: Lang) => void;
  onTheme: (value: Theme) => void;
  onDetectCli: () => void;
  onSyncTemplates: () => void;
  onAutoDownload: (value: boolean) => void;
};

/** 设置页：语言、主题、引擎、CLI、版本与更新检查。 */
export default function SettingsView(props: Props) {
  const {
    lang, theme, version, cliPath, autoDownload,
    onLang, onTheme, onDetectCli, onSyncTemplates, onAutoDownload,
  } = props;
  const detectedChannel = detectChannel();
  const t = (key: string) => translate(lang, key);
  const [checking, setChecking] = useState(false);
  const [result, setResult] = useState<{ info?: UpdateInfo; error?: string } | null>(null);


  const runCheck = async () => {
    setChecking(true);
    setResult(null);
    const outcome = await checkUpdate(version, detectedChannel);
    setResult(outcome.ok ? { info: outcome.info } : { error: outcome.error });
    setChecking(false);
  };

  return (
    <div className="settings-view">
      <div className="canvas-toolbar">
        <div>
          <p className="eyebrow">DECK</p>
          <h1>{t("settings.title")}</h1>
        </div>
      </div>

      <div className="settings-grid">
        <section className="panel settings-section">
          <h2>{t("settings.language")} / {t("settings.theme")}</h2>
          <label>{t("settings.language")}
            <select value={lang} onChange={(e) => onLang(e.target.value as Lang)}>
              {LANGS.map((item) => <option key={item.value} value={item.value}>{item.label}</option>)}
            </select>
          </label>
          <label>{t("settings.theme")}
            <select value={theme} onChange={(e) => onTheme(e.target.value as Theme)}>
              <option value="dark">{t("settings.theme.dark")}</option>
              <option value="light">{t("settings.theme.light")}</option>
            </select>
          </label>
        </section>

        <section className="panel settings-section">
          <h2>Deck Core</h2>
          <label>{t("settings.cliCore")}
            <input value={cliPath} readOnly title={cliPath} />
          </label>
          <button className="small" onClick={onDetectCli}>{t("settings.detect")}</button>
          <button className="small" onClick={onSyncTemplates}>{t("settings.syncTemplates")}</button>
          <p className="muted">{t("settings.cliCoreHint")}</p>
        </section>

        <section className="panel settings-section">
          <h2>{t("settings.version")} / {t("settings.update")}</h2>
          <div className="settings-version">
            <span>{t("settings.version")}</span><strong>{version.trim()}</strong>
          </div>
          <label className="settings-check">
            <input type="checkbox" checked={autoDownload} onChange={(e) => onAutoDownload(e.target.checked)} />
            {t("settings.autoDownload")}
          </label>
          <div className="settings-version"><span>{t("settings.updateChannel")}</span><strong>{t("settings.channelAuto")} · {detectedChannel}</strong></div>
          <button className="primary small" disabled={checking || detectedChannel === "appstore"} onClick={() => void runCheck()}>
            {checking ? t("settings.checking") : t("settings.checkUpdate")}
          </button>
          <p className="muted">{t("settings.updateHint")}</p>
          {detectedChannel === "appstore" && <p className="muted">{t("settings.storeUpdate")}</p>}
          {result?.info && (
            <div className="update-result">
              {result.info.hasUpdate ? (
                <>
                  <strong>{t("settings.available")}: v{result.info.latest}</strong>
                  {result.info.notes && <p className="muted">{result.info.notes.slice(0, 300)}</p>}
                  <a className="small" href={result.info.downloadPage} target="_blank" rel="noreferrer">
                    {t("settings.downloadPage")}
                  </a>
                </>
              ) : <strong>{t("settings.latest")}</strong>}
            </div>
          )}
          {result?.error && <p className="warn-text">{t("settings.checkFailed")}: {result.error}</p>}
        </section>
      </div>
    </div>
  );
}
