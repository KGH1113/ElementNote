//! ElementNote on Windows draws its windows with the system's Evergreen
//! WebView2 runtime; the package carries none of its own. Without the runtime
//! no window can be built and the app would end without a word, so it tells
//! the player what to install instead.

/// Microsoft's Evergreen bootstrapper: the browser downloads its installer.
#[cfg(target_os = "windows")]
const INSTALLER_URL: &str = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

/// What the player reads when the runtime is missing.
#[derive(Debug, PartialEq, Eq)]
pub(crate) struct MissingRuntimeMessage {
    pub title: &'static str,
    pub body: &'static str,
}

impl MissingRuntimeMessage {
    pub(crate) fn new(korean: bool) -> Self {
        let body = if korean {
            "Microsoft Edge WebView2 런타임을 설치한 뒤 다시 열면 ElementNote를 쓸 수 있어요.\n\n설치 파일을 받을까요?"
        } else {
            "Install the Microsoft Edge WebView2 Runtime, then reopen ElementNote to use it.\n\nDownload the installer?"
        };
        Self {
            title: "ElementNote",
            body,
        }
    }
}

/// The app's saved language wins; a first run follows the system, as the
/// settings window does. The message exists in Korean and English only.
pub(crate) fn speaks_korean(saved_language: Option<&str>, system_is_korean: bool) -> bool {
    match saved_language {
        Some(language) => {
            let language = language.trim().to_ascii_lowercase();
            language == "ko" || language.starts_with("ko-")
        }
        None => system_is_korean,
    }
}

#[cfg(target_os = "windows")]
pub(crate) fn is_installed() -> bool {
    tauri::webview_version().is_ok_and(|version| !version.trim().is_empty())
}

#[cfg(target_os = "windows")]
pub(crate) fn system_is_korean() -> bool {
    use windows::Win32::Globalization::GetUserDefaultUILanguage;

    const PRIMARY_LANGUAGE_MASK: u16 = 0x3ff;
    const LANG_KOREAN: u16 = 0x12;
    (unsafe { GetUserDefaultUILanguage() } & PRIMARY_LANGUAGE_MASK) == LANG_KOREAN
}

/// Asks in front of every window, the game's too: a game launch would
/// otherwise leave the question behind the game, an app running with nothing
/// on screen. The installer download opens when the player agrees.
#[cfg(target_os = "windows")]
pub(crate) fn offer_installer(message: &MissingRuntimeMessage) {
    use windows::core::HSTRING;
    use windows::Win32::UI::WindowsAndMessaging::{
        MessageBoxW, IDYES, MB_ICONWARNING, MB_SETFOREGROUND, MB_TOPMOST, MB_YESNO,
    };

    let answer = unsafe {
        MessageBoxW(
            None,
            &HSTRING::from(message.body),
            &HSTRING::from(message.title),
            MB_YESNO | MB_ICONWARNING | MB_SETFOREGROUND | MB_TOPMOST,
        )
    };
    if answer == IDYES {
        if let Err(err) = open::that(INSTALLER_URL) {
            log::warn!("failed to open the WebView2 installer download: {err}");
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn saved_language_decides_before_the_system() {
        assert!(speaks_korean(Some("ko"), false));
        assert!(speaks_korean(Some("ko-KR"), false));
        assert!(!speaks_korean(Some("en"), true));
        assert!(!speaks_korean(Some("zh-cn"), true));
    }

    #[test]
    fn first_run_follows_the_system() {
        assert!(speaks_korean(None, true));
        assert!(!speaks_korean(None, false));
    }

    #[test]
    fn message_names_the_runtime_in_both_languages() {
        for korean in [true, false] {
            let message = MissingRuntimeMessage::new(korean);
            assert_eq!(message.title, "ElementNote");
            assert!(message.body.contains("Microsoft Edge WebView2"));
        }
    }
}
