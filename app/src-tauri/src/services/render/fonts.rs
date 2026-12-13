//! A render page waits for its fonts before it says it is ready. A web font whose
//! server never answers kept that wait going until the render gave up on the key
//! viewers, so the page never fetches fonts itself: their files and the stylesheets
//! that import them are fetched here, within a deadline, and handed over as data URLs.
//! A font that does not arrive in time is replaced by one that fails at once, so the
//! page draws with the fallback font from the first frame to the last.
use base64::Engine;
use parking_lot::Mutex;
use std::{
    collections::{HashMap, HashSet},
    ops::Range,
    sync::Arc,
    time::Duration,
};
use tokio::time::Instant;

use crate::commands::editor::css::fetch_remote;

/// The page has 20 s to get ready; fonts may take this much of it.
const DEADLINE: Duration = Duration::from_secs(6);
/// Imports of imports, as Google Fonts' CSS can be imported from a user stylesheet.
const IMPORT_DEPTH: usize = 2;
const MAX_FONT_BYTES: usize = 16 * 1024 * 1024;
const MAX_CSS_BYTES: usize = 1024 * 1024;
/// A source that fails at once: the page falls back without waiting.
const UNAVAILABLE: &str = "url(\"data:,\")";

/// Files fetched by earlier renders, by URL. Failures are not kept: the network may be
/// back by the next render.
#[derive(Default)]
pub struct FontCache(Mutex<HashMap<String, Arc<str>>>);

pub struct Frozen {
    pub css: Vec<String>,
    /// URLs that did not arrive in time or failed.
    pub failed: Vec<String>,
}

/// Each stylesheet with its remote imports inlined and every remote `@font-face`
/// source replaced by a data URL.
pub async fn freeze(cache: &FontCache, css: Vec<String>) -> Frozen {
    let deadline = Instant::now() + DEADLINE;
    let mut failed = Vec::new();
    let mut css = css;
    for _ in 0..IMPORT_DEPTH {
        let urls = unique(
            css.iter()
                .flat_map(|text| imports(text))
                .map(|found| found.url),
        );
        if urls.is_empty() {
            break;
        }
        let fetched = fetch_all(cache, urls, deadline, Kind::Stylesheet, &mut failed).await;
        css = css
            .iter()
            .map(|text| {
                replace(text, &imports(text), |found| {
                    Some(
                        fetched
                            .get(&found.url)
                            .map_or(String::new(), |css| css.to_string()),
                    )
                })
            })
            .collect();
    }
    let urls = unique(
        css.iter()
            .flat_map(|text| font_sources(text))
            .map(|found| found.url)
            .filter(|url| is_remote(url)),
    );
    let fetched = fetch_all(cache, urls, deadline, Kind::Font, &mut failed).await;
    let css = css
        .iter()
        .map(|text| {
            replace(text, &font_sources(text), |found| {
                is_remote(&found.url).then(|| {
                    fetched
                        .get(&found.url)
                        .map_or(UNAVAILABLE.to_string(), |data| format!("url(\"{data}\")"))
                })
            })
        })
        .collect();
    failed.sort();
    failed.dedup();
    Frozen { css, failed }
}

/// A piece of CSS that names a URL: a whole `@import` statement, or a `url(...)`.
struct Found {
    range: Range<usize>,
    url: String,
}

/// `@import` statements that name a remote stylesheet.
fn imports(css: &str) -> Vec<Found> {
    // ASCII lowercasing keeps byte offsets, so positions found in it hold in `css`.
    let lower = css.to_ascii_lowercase();
    let mut found = Vec::new();
    let mut from = 0;
    while let Some(at) = lower[from..].find("@import").map(|index| from + index) {
        let end = lower[at..]
            .find(';')
            .map_or(css.len(), |index| at + index + 1);
        let statement = &lower[at..end];
        let start = [statement.find("http://"), statement.find("https://")]
            .into_iter()
            .flatten()
            .min();
        if let Some(start) = start.map(|index| at + index) {
            let length = css[start..end]
                .find(|c: char| matches!(c, '"' | '\'' | ')' | ';') || c.is_whitespace())
                .unwrap_or(end - start);
            found.push(Found {
                range: at..end,
                url: css[start..start + length].to_string(),
            });
        }
        from = end;
    }
    found
}

/// The `url(...)` sources of every `@font-face` rule. A background image elsewhere is
/// not something the page waits for, so it stays as it is.
fn font_sources(css: &str) -> Vec<Found> {
    let lower = css.to_ascii_lowercase();
    let mut found = Vec::new();
    let mut from = 0;
    while let Some(at) = lower[from..].find("@font-face").map(|index| from + index) {
        let Some(open) = lower[at..].find('{').map(|index| at + index) else {
            break;
        };
        let close = lower[open..]
            .find('}')
            .map_or(css.len(), |index| open + index + 1);
        found.extend(urls(css, &lower, open..close));
        from = close;
    }
    found
}

fn urls(css: &str, lower: &str, block: Range<usize>) -> Vec<Found> {
    let mut found = Vec::new();
    let mut from = block.start;
    while let Some(at) = lower[from..block.end]
        .find("url(")
        .map(|index| from + index)
    {
        let mut start = at + "url(".len();
        start += css[start..block.end].len() - css[start..block.end].trim_start().len();
        let quote = css[start..]
            .chars()
            .next()
            .filter(|c| matches!(c, '"' | '\''));
        let value = start + quote.map_or(0, char::len_utf8);
        let Some(value_end) = css[value..block.end]
            .find(|c: char| quote.map_or(c == ')', |quote| c == quote))
            .map(|index| value + index)
        else {
            break;
        };
        let Some(close) = css[value_end..block.end]
            .find(')')
            .map(|index| value_end + index)
        else {
            break;
        };
        found.push(Found {
            range: at..close + 1,
            url: css[value..value_end].trim().to_string(),
        });
        from = close + 1;
    }
    found
}

/// `css` with each found piece replaced by what `with` gives, or kept when it gives none.
fn replace(css: &str, found: &[Found], with: impl Fn(&Found) -> Option<String>) -> String {
    let mut out = String::with_capacity(css.len());
    let mut kept = 0;
    for piece in found {
        if let Some(replacement) = with(piece) {
            out.push_str(&css[kept..piece.range.start]);
            out.push_str(&replacement);
            kept = piece.range.end;
        }
    }
    out.push_str(&css[kept..]);
    out
}

fn unique(urls: impl Iterator<Item = String>) -> Vec<String> {
    let mut seen = HashSet::new();
    urls.filter(|url| seen.insert(url.clone())).collect()
}

#[derive(Clone, Copy)]
enum Kind {
    Stylesheet,
    Font,
}

fn is_remote(url: &str) -> bool {
    let lower = url.trim_start().to_ascii_lowercase();
    lower.starts_with("http://") || lower.starts_with("https://")
}

/// Fetches every URL at once; whatever has not arrived by `deadline` counts as failed.
async fn fetch_all(
    cache: &FontCache,
    urls: Vec<String>,
    deadline: Instant,
    kind: Kind,
    failed: &mut Vec<String>,
) -> HashMap<String, Arc<str>> {
    let mut found = HashMap::new();
    let mut pending = Vec::new();
    for url in urls {
        match cache.0.lock().get(&url) {
            Some(value) => {
                found.insert(url, Arc::clone(value));
            }
            None => pending.push(url),
        }
    }
    let fetches = pending.into_iter().map(|url| async move {
        let task = tauri::async_runtime::spawn_blocking({
            let url = url.clone();
            move || fetch(&url, kind)
        });
        let result = match tokio::time::timeout_at(deadline, task).await {
            Ok(Ok(Ok(value))) => Ok(value),
            Ok(Ok(Err(error))) => Err(error),
            Ok(Err(error)) => Err(error.to_string()),
            Err(_) => Err("no answer in time".to_string()),
        };
        (url, result)
    });
    for (url, result) in futures_util::future::join_all(fetches).await {
        match result {
            Ok(value) => {
                let value: Arc<str> = value.into();
                cache.0.lock().insert(url.clone(), Arc::clone(&value));
                found.insert(url, value);
            }
            Err(error) => {
                log::warn!("[render] could not fetch {url} for the key viewers: {error}");
                failed.push(url);
            }
        }
    }
    found
}

fn fetch(url: &str, kind: Kind) -> Result<String, String> {
    match kind {
        Kind::Stylesheet => {
            let body = fetch_remote(url, "text/css,*/*;q=0.1", MAX_CSS_BYTES)
                .map_err(|error| error.to_string())?;
            Ok(absolute_font_urls(
                &String::from_utf8_lossy(&body.bytes),
                &body.final_url,
            ))
        }
        Kind::Font => {
            let body = fetch_remote(url, "font/woff2,font/*,*/*;q=0.1", MAX_FONT_BYTES)
                .map_err(|error| error.to_string())?;
            let mime = font_mime(body.content_type.as_deref(), &body.final_url);
            Ok(format!(
                "data:{mime};base64,{}",
                base64::engine::general_purpose::STANDARD.encode(&body.bytes)
            ))
        }
    }
}

/// An imported stylesheet's relative font sources point next to it; inlined, they
/// would point at the page instead.
fn absolute_font_urls(css: &str, base: &str) -> String {
    let Ok(base) = url::Url::parse(base) else {
        return css.to_string();
    };
    replace(css, &font_sources(css), |found| {
        if found.url.starts_with("data:") || is_remote(&found.url) {
            return None;
        }
        base.join(&found.url)
            .ok()
            .map(|url| format!("url(\"{url}\")"))
    })
}

fn font_mime(content_type: Option<&str>, url: &str) -> &'static str {
    let declared = content_type
        .and_then(|value| value.split(';').next())
        .map(|value| value.trim().to_ascii_lowercase());
    match declared.as_deref() {
        Some("font/woff2") => return "font/woff2",
        Some("font/woff" | "application/font-woff") => return "font/woff",
        Some("font/ttf" | "application/x-font-ttf") => return "font/ttf",
        Some("font/otf" | "application/x-font-opentype") => return "font/otf",
        _ => {}
    }
    let path = url
        .split(['?', '#'])
        .next()
        .unwrap_or(url)
        .to_ascii_lowercase();
    match path.rsplit('.').next() {
        Some("woff2") => "font/woff2",
        Some("woff") => "font/woff",
        Some("otf") => "font/otf",
        _ => "font/ttf",
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn imports_and_font_sources_are_found() {
        let css = r#"@import url("https://fonts.example/css?family=A") screen;
@font-face { font-family: 'B'; src: url('https://cdn.example/b.woff2') format('woff2'), url(local.woff); }
.key { background: url("https://cdn.example/bg.png"); }"#;
        let imports: Vec<_> = imports(css).into_iter().map(|found| found.url).collect();
        assert_eq!(imports, ["https://fonts.example/css?family=A"]);
        let fonts: Vec<_> = font_sources(css)
            .into_iter()
            .map(|found| found.url)
            .collect();
        assert_eq!(fonts, ["https://cdn.example/b.woff2", "local.woff"]);
        // Only font sources: a background image is not something the page waits for.
    }

    #[test]
    fn an_import_is_replaced_whole_and_unclosed_css_is_left_alone() {
        let css = "a{} @import 'https://x.example/a.css' screen; b{} @font-face { src: url(\"https://x.example/f";
        let found = imports(css);
        assert_eq!(found[0].url, "https://x.example/a.css");
        assert_eq!(
            replace(css, &found, |_| Some(String::new())),
            "a{}  b{} @font-face { src: url(\"https://x.example/f"
        );
        assert!(font_sources(css).is_empty());
    }

    #[test]
    fn relative_sources_of_an_imported_sheet_point_next_to_it() {
        let css = "@font-face { src: url(./files/a.woff2), url('data:font/woff2;base64,AA') }";
        assert_eq!(
            absolute_font_urls(css, "https://cdn.example/pkg/index.css"),
            "@font-face { src: url(\"https://cdn.example/pkg/files/a.woff2\"), url('data:font/woff2;base64,AA') }"
        );
    }

    #[test]
    fn mime_comes_from_the_header_or_the_extension() {
        assert_eq!(
            font_mime(Some("font/woff2; charset=binary"), "x"),
            "font/woff2"
        );
        assert_eq!(
            font_mime(Some("application/octet-stream"), "https://a/b.woff?v=1"),
            "font/woff"
        );
        assert_eq!(font_mime(None, "https://a/b.otf"), "font/otf");
    }

    #[tokio::test]
    async fn a_font_that_cannot_be_fetched_fails_at_once_in_the_page() {
        let cache = FontCache::default();
        let css = "@font-face { font-family: 'A'; src: url('http://127.0.0.1:9/a.woff') format('woff'); }";
        let frozen = freeze(&cache, vec![css.to_string()]).await;
        assert_eq!(frozen.failed, ["http://127.0.0.1:9/a.woff"]);
        assert_eq!(
            frozen.css,
            ["@font-face { font-family: 'A'; src: url(\"data:,\") format('woff'); }"]
        );
    }

    #[tokio::test]
    async fn cached_fonts_are_used_without_fetching() {
        let cache = FontCache::default();
        cache.0.lock().insert(
            "https://cdn.example/a.woff2".into(),
            Arc::from("data:font/woff2;base64,AA"),
        );
        let css = "@font-face { src: url(https://cdn.example/a.woff2) }";
        let frozen = freeze(&cache, vec![css.to_string()]).await;
        assert!(frozen.failed.is_empty());
        assert_eq!(
            frozen.css,
            ["@font-face { src: url(\"data:font/woff2;base64,AA\") }"]
        );
    }
}
