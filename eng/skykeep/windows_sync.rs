use quince_icloud::courier::{self, Courier, Failure, Identity};
use std::sync::atomic::{AtomicBool, AtomicU8, Ordering};
use std::sync::{mpsc, Arc, Mutex as StdMutex};
use std::time::{Duration, Instant};

#[uniffi::export]
pub fn engine_version() -> String {
    env!("CARGO_PKG_VERSION").to_string()
}

#[uniffi::export]
pub fn apple_reachable() -> Result<bool, EngineError> {
    runtime().block_on(async {
        let http = quince_auth::apple_only()
            .build()
            .map_err(|e| EngineError::Failed {
                reason: e.to_string(),
            })?;
        Ok(http
            .get("https://setup.icloud.com/setup/ws/1/validate")
            .send()
            .await
            .is_ok())
    })
}

#[derive(uniffi::Record, Debug, Clone, PartialEq, Eq)]
pub struct RPendingChange {
    pub id: i64,
    pub service: String,
    pub record: String,
    pub kind: String,
    pub what: String,
    pub tries: i64,
}

#[derive(uniffi::Record, Debug, Clone, PartialEq, Eq)]
pub struct RAccountInfo {
    pub apple_id: Option<String>,
    pub account_name: Option<String>,
    pub account_email: Option<String>,
    pub account_tag: Option<String>,
    pub web_origin: String,
    pub is_regional: bool,
    pub standing: String,
}

#[derive(uniffi::Enum, Debug, Clone, Copy, PartialEq, Eq)]
pub enum WindowPresence {
    Focused,
    Open,
    Hidden,
}

#[derive(uniffi::Enum, Debug, Clone, PartialEq, Eq)]
pub enum PushEvent {
    Changed { service: String },
    ChannelUp,
    ChannelDown { reason: String },
    ReauthRequired,
    Timeout,
    Stopped,
}

const PUSH_RENEW_REGISTRATION: Duration = Duration::from_secs(11 * 60 * 60);
const PUSH_TOKEN_LIFE: Duration = Duration::from_secs(23 * 60 * 60);
const PUSH_SETTLE: Duration = Duration::from_millis(250);
const PUSH_SAFETY_CHECK: Duration = Duration::from_secs(2 * 60);
const PUSH_STABLE_THRESHOLD: Duration = Duration::from_secs(60);

fn container_to_service(container: &str) -> Option<&'static str> {
    match container {
        "com.apple.notes" => Some("notes"),
        "com.apple.reminders" => Some("reminders"),
        "com.apple.photos.cloud" => Some("photos"),
        _ => None,
    }
}

fn push_registry(web_origin: &str) -> &'static str {
    if web_origin == "https://www.icloud.com" {
        courier::REGISTRY
    } else {
        courier::REGIONAL_REGISTRY
    }
}

fn poll_interval_for(presence_code: u8) -> Duration {
    match presence_code {
        0 => Duration::from_secs(5),  // Focused
        1 => Duration::from_secs(15), // Open
        _ => Duration::from_secs(60), // Hidden / Minimized
    }
}

fn presence_to_u8(p: WindowPresence) -> u8 {
    match p {
        WindowPresence::Focused => 0,
        WindowPresence::Open => 1,
        WindowPresence::Hidden => 2,
    }
}

fn doubling_backoff(base: Duration, failures: u32, cap: Duration) -> Duration {
    let shift = failures.saturating_sub(1).min(16);
    base.saturating_mul(1u32 << shift).min(cap)
}

#[derive(uniffi::Object)]
pub struct PushWatcher {
    rx: StdMutex<mpsc::Receiver<PushEvent>>,
    tx: mpsc::Sender<PushEvent>,
    stopped: Arc<AtomicBool>,
    presence: Arc<AtomicU8>,
    wake_notify: Arc<tokio::sync::Notify>,
    handles: StdMutex<Vec<tokio::task::JoinHandle<()>>>,
}

#[uniffi::export]
impl PushWatcher {
    /// Block up to `timeout_ms` for the next push/poll event.
    pub fn next_event(&self, timeout_ms: u32) -> PushEvent {
        if self.stopped.load(Ordering::SeqCst) {
            return PushEvent::Stopped;
        }
        let guard = self
            .rx
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        match guard.recv_timeout(Duration::from_millis(u64::from(timeout_ms))) {
            Ok(ev) => ev,
            Err(mpsc::RecvTimeoutError::Timeout) => {
                if self.stopped.load(Ordering::SeqCst) {
                    PushEvent::Stopped
                } else {
                    PushEvent::Timeout
                }
            }
            Err(mpsc::RecvTimeoutError::Disconnected) => PushEvent::Stopped,
        }
    }

    /// Inform the fallback poller of the window's focus/visibility state.
    pub fn set_presence(&self, presence: WindowPresence) {
        let prev = self
            .presence
            .swap(presence_to_u8(presence), Ordering::SeqCst);
        if presence == WindowPresence::Focused && prev != 0 {
            self.wake_notify.notify_waiters();
        }
    }

    /// Wake the live channel retry / fallback poller immediately (e.g., on focus or network return).
    pub fn wake(&self) {
        self.wake_notify.notify_waiters();
    }

    /// Stop background Web Push & polling tasks immediately and unblock `next_event`.
    pub fn stop(&self) {
        if !self.stopped.swap(true, Ordering::SeqCst) {
            self.wake_notify.notify_waiters();
            let mut handles = self
                .handles
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            for handle in handles.drain(..) {
                handle.abort();
            }
            let _ = self.tx.send(PushEvent::Stopped);
        }
    }
}

impl Drop for PushWatcher {
    fn drop(&mut self) {
        self.stop();
    }
}

async fn run_courier_loop(
    http: reqwest::Client,
    dsid: String,
    web_origin: &'static str,
    containers: Vec<String>,
    tx: mpsc::Sender<PushEvent>,
    stopped: Arc<AtomicBool>,
    live: Arc<AtomicBool>,
    catch_up: Arc<AtomicBool>,
    wake_notify: Arc<tokio::sync::Notify>,
) {
    let mut identity = Identity::new();
    let mut failures: u32 = 0;
    let registry = push_registry(web_origin);

    while !stopped.load(Ordering::SeqCst) {
        let opened = Instant::now();
        let container_refs: Vec<&str> = containers.iter().map(String::as_str).collect();
        let connect_result = async {
            let mut channel =
                Courier::connect(courier::SERVER, web_origin, &mut identity, &container_refs)
                    .await?;
            if let Err(f) = channel.register(&http, registry, &identity, &dsid).await {
                channel.close().await;
                return Err(f);
            }
            Ok(channel)
        }
        .await;

        let failure = match connect_result {
            Err(f) => Some(f),
            Ok(mut channel) => {
                failures = 0;
                live.store(true, Ordering::SeqCst);
                catch_up.store(true, Ordering::SeqCst);
                wake_notify.notify_waiters();
                let _ = tx.send(PushEvent::ChannelUp);

                let mut registered = Instant::now();
                let lost = loop {
                    if stopped.load(Ordering::SeqCst) {
                        break None;
                    }
                    if opened.elapsed() >= PUSH_TOKEN_LIFE {
                        break None;
                    }
                    if registered.elapsed() >= PUSH_RENEW_REGISTRATION {
                        if let Err(f) = channel.register(&http, registry, &identity, &dsid).await {
                            break Some(f);
                        }
                        registered = Instant::now();
                    }
                    match channel.next(Duration::from_secs(20)).await {
                        Ok(Some(courier::Event::Changed(container))) => {
                            let mut changed_services: Vec<&'static str> = Vec::new();
                            if let Some(svc) = container_to_service(&container) {
                                changed_services.push(svc);
                            }
                            // Coalesce bursts emitted for a single phone edit (~250ms settle window).
                            let settle_until = Instant::now() + PUSH_SETTLE;
                            while Instant::now() < settle_until && !stopped.load(Ordering::SeqCst) {
                                let rem = settle_until.saturating_duration_since(Instant::now());
                                if rem.is_zero() {
                                    break;
                                }
                                match channel.next(rem).await {
                                    Ok(Some(courier::Event::Changed(more))) => {
                                        if let Some(svc) = container_to_service(&more) {
                                            if !changed_services.contains(&svc) {
                                                changed_services.push(svc);
                                            }
                                        }
                                    }
                                    Ok(_) => break,
                                    Err(_) => break,
                                }
                            }
                            for svc in changed_services {
                                let _ = tx.send(PushEvent::Changed {
                                    service: svc.to_string(),
                                });
                            }
                        }
                        Ok(Some(courier::Event::Other) | None) => {}
                        Err(f) => break Some(f),
                    }
                };

                live.store(false, Ordering::SeqCst);
                wake_notify.notify_waiters();
                channel.close().await;

                if stopped.load(Ordering::SeqCst) {
                    return;
                }
                if lost.is_none() {
                    // Token lifetime elapsed; rotate cleanly without backoff.
                    identity.forget_token();
                    continue;
                }
                if opened.elapsed() >= PUSH_STABLE_THRESHOLD {
                    failures = 0;
                }
                lost
            }
        };

        let Some(failure) = failure else {
            continue;
        };

        failures = failures.saturating_add(1);
        let (wait, may_wake_retry) = match &failure {
            Failure::Reauth => {
                let _ = tx.send(PushEvent::ReauthRequired);
                (Duration::from_secs(10 * 60), false)
            }
            Failure::Refused(why) => {
                identity = Identity::new();
                let _ = tx.send(PushEvent::ChannelDown {
                    reason: why.clone(),
                });
                (
                    doubling_backoff(Duration::from_secs(30 * 60), failures, Duration::from_secs(6 * 60 * 60)),
                    false,
                )
            }
            Failure::RateLimited(asked) => {
                let _ = tx.send(PushEvent::ChannelDown {
                    reason: failure.to_string(),
                });
                let base = doubling_backoff(Duration::from_secs(2), failures, Duration::from_secs(5 * 60));
                ((*asked).max(base), false)
            }
            Failure::Transient(why) => {
                let _ = tx.send(PushEvent::ChannelDown {
                    reason: why.clone(),
                });
                (
                    doubling_backoff(Duration::from_secs(2), failures, Duration::from_secs(5 * 60)),
                    true,
                )
            }
        };

        let until = Instant::now() + wait;
        while Instant::now() < until && !stopped.load(Ordering::SeqCst) {
            let rem = until.saturating_duration_since(Instant::now());
            if rem.is_zero() {
                break;
            }
            let woke = tokio::time::timeout(rem, wake_notify.notified())
                .await
                .is_ok();
            if woke && may_wake_retry {
                break;
            }
        }
    }
}

async fn run_poll_loop(
    http: reqwest::Client,
    root: String,
    params: Vec<(String, String)>,
    containers: Vec<String>,
    tx: mpsc::Sender<PushEvent>,
    stopped: Arc<AtomicBool>,
    live: Arc<AtomicBool>,
    catch_up: Arc<AtomicBool>,
    presence: Arc<AtomicU8>,
    wake_notify: Arc<tokio::sync::Notify>,
) {
    let mut tokens: Vec<Option<String>> = vec![None; containers.len()];
    let mut seeded = false;
    let mut fail_count: u32 = 0;

    while !stopped.load(Ordering::SeqCst) {
        let is_live = live.load(Ordering::SeqCst);
        let need_catch_up = catch_up.swap(false, Ordering::SeqCst);
        let cur_presence = presence.load(Ordering::SeqCst);

        if seeded && is_live && !need_catch_up {
            let _ = tokio::time::timeout(PUSH_SAFETY_CHECK, wake_notify.notified()).await;
            if stopped.load(Ordering::SeqCst) {
                return;
            }
            if live.load(Ordering::SeqCst)
                && !catch_up.load(Ordering::SeqCst)
                && presence.load(Ordering::SeqCst) == 2
            {
                continue;
            }
        } else if seeded && !need_catch_up {
            let base = poll_interval_for(cur_presence);
            let wait = if fail_count > 0 {
                doubling_backoff(Duration::from_secs(5), fail_count, Duration::from_secs(5 * 60))
                    .max(base)
            } else {
                base
            };
            let _ = tokio::time::timeout(wait, wake_notify.notified()).await;
            if stopped.load(Ordering::SeqCst) {
                return;
            }
        }

        let mut had_error = false;
        for (i, container) in containers.iter().enumerate() {
            if stopped.load(Ordering::SeqCst) {
                return;
            }
            match quince_icloud::push::database_changed(
                &http,
                &root,
                &params,
                container,
                tokens[i].as_deref(),
            )
            .await
            {
                Ok((moved, next_token)) => {
                    tokens[i] = next_token;
                    if moved {
                        if let Some(svc) = container_to_service(container) {
                            let _ = tx.send(PushEvent::Changed {
                                service: svc.to_string(),
                            });
                        }
                    }
                }
                Err(quince_icloud::Error::StaleCursor) => {
                    tokens[i] = None;
                    if let Some(svc) = container_to_service(container) {
                        let _ = tx.send(PushEvent::Changed {
                            service: svc.to_string(),
                        });
                    }
                }
                Err(quince_icloud::Error::ReauthRequired) => {
                    had_error = true;
                    let _ = tx.send(PushEvent::ReauthRequired);
                    break;
                }
                Err(_) => {
                    had_error = true;
                }
            }
        }
        seeded = true;
        if had_error {
            fail_count = fail_count.saturating_add(1);
        } else {
            fail_count = 0;
        }
    }
}

fn pending_items_in_library(
    l: &Library,
    service: Option<&str>,
) -> quince_core::Result<Vec<RPendingChange>> {
    let rows = match service.map(str::trim).filter(|s| !s.is_empty()) {
        Some(svc) => l.outbox_pending(svc)?,
        None => l.outbox_all_pending()?,
    };
    Ok(rows
        .into_iter()
        .map(|p| {
            let what = quince_sync::queue::content_of(&p);
            let shown = quince_sync::calendar::service_shown(&p.service).to_string();
            RPendingChange {
                id: p.id,
                service: shown,
                record: p.record,
                kind: p.kind,
                what,
                tries: p.tries,
            }
        })
        .collect())
}

#[uniffi::export]
impl Account {
    /// Count of pending local outbox changes for one service (`"notes"` / `"reminders"`), or all when `None`.
    pub fn outbox_pending_count(&self, service: Option<String>) -> Result<u32, EngineError> {
        let (lock, _) = self.library()?;
        runtime().block_on(async {
            let l = lock.lock().await;
            let n = match service.as_deref().map(str::trim).filter(|s| !s.is_empty()) {
                Some(svc) => l.outbox_pending(svc).map_err(failed)?.len(),
                None => l.outbox_count().map_err(failed)?,
            };
            Ok(u32::try_from(n).unwrap_or(u32::MAX))
        })
    }

    /// Detailed pending local outbox changes for one service or all services, oldest first.
    pub fn outbox_pending_items(
        &self,
        service: Option<String>,
    ) -> Result<Vec<RPendingChange>, EngineError> {
        let (lock, _) = self.library()?;
        runtime().block_on(async {
            let l = lock.lock().await;
            pending_items_in_library(&l, service.as_deref()).map_err(failed)
        })
    }

    /// Signed-in account metadata and standing from the current iCloud session.
    pub fn account_info(&self) -> RAccountInfo {
        let c = self.client();
        let s = c.session();
        let origin = quince_auth::web_origin().to_string();
        let is_regional = origin != "https://www.icloud.com";
        let standing = format!("{:?}", c.standing()).to_ascii_lowercase();
        let tag = quince_sync::queue::asked_as(&c.service_params());
        RAccountInfo {
            apple_id: s.apple_id.clone(),
            account_name: s.account_name.clone(),
            account_email: s.account_email.clone(),
            account_tag: tag,
            web_origin: origin,
            is_regional,
            standing,
        }
    }

    /// Start a real-time CloudKit Web Push + lightweight fallback polling watcher for the requested containers.
    pub fn open_push_watcher(
        &self,
        containers: Vec<String>,
    ) -> Result<Arc<PushWatcher>, EngineError> {
        let clean_containers: Vec<String> = containers
            .into_iter()
            .map(|c| c.trim().to_string())
            .filter(|c| container_to_service(c).is_some())
            .collect();
        if clean_containers.is_empty() {
            return Err(failed("At least one supported CloudKit container is required."));
        }
        let (http, dsid, root, params, web_origin) = {
            let c = self.client();
            let s = c.session();
            let dsid = s
                .dsid
                .clone()
                .ok_or_else(|| failed("Sign in before opening a push watcher."))?;
            let root = s
                .service_url("ckdatabasews")
                .ok_or_else(|| failed("Apple hasn't offered CloudKit for this account."))?;
            (
                c.http().clone(),
                dsid,
                root,
                c.service_params(),
                quince_auth::web_origin(),
            )
        };

        let (tx, rx) = mpsc::channel();
        let stopped = Arc::new(AtomicBool::new(false));
        let live = Arc::new(AtomicBool::new(false));
        let catch_up = Arc::new(AtomicBool::new(false));
        let presence = Arc::new(AtomicU8::new(0));
        let wake_notify = Arc::new(tokio::sync::Notify::new());

        let h_courier = runtime().spawn(run_courier_loop(
            http.clone(),
            dsid,
            web_origin,
            clean_containers.clone(),
            tx.clone(),
            Arc::clone(&stopped),
            Arc::clone(&live),
            Arc::clone(&catch_up),
            Arc::clone(&wake_notify),
        ));
        let h_poll = runtime().spawn(run_poll_loop(
            http,
            root,
            params,
            clean_containers,
            tx.clone(),
            Arc::clone(&stopped),
            Arc::clone(&live),
            Arc::clone(&catch_up),
            Arc::clone(&presence),
            Arc::clone(&wake_notify),
        ));

        Ok(Arc::new(PushWatcher {
            rx: StdMutex::new(rx),
            tx,
            stopped,
            presence,
            wake_notify,
            handles: StdMutex::new(vec![h_courier, h_poll]),
        }))
    }
}

#[cfg(test)]
mod windows_sync_tests {
    use super::*;

    #[test]
    fn pending_items_filters_by_service_and_returns_all_when_none() {
        let mut l = Library::in_memory().unwrap();
        l.outbox_push("notes", "Note/1", "save", r#"{"title":"Alpha"}"#)
            .unwrap();
        l.outbox_push("reminders", "Reminder/1", "create", r#"{"title":"Milk"}"#)
            .unwrap();

        let notes_only = pending_items_in_library(&l, Some("notes")).unwrap();
        assert_eq!(notes_only.len(), 1);
        assert_eq!(notes_only[0].service, "notes");
        assert_eq!(notes_only[0].record, "Note/1");

        let reminders_only = pending_items_in_library(&l, Some("reminders")).unwrap();
        assert_eq!(reminders_only.len(), 1);
        assert_eq!(reminders_only[0].service, "reminders");

        let all = pending_items_in_library(&l, None).unwrap();
        assert_eq!(all.len(), 2);
    }

    #[test]
    fn push_watcher_stop_unblocks_next_event() {
        let (tx, rx) = mpsc::channel();
        let watcher = PushWatcher {
            rx: StdMutex::new(rx),
            tx,
            stopped: Arc::new(AtomicBool::new(false)),
            presence: Arc::new(AtomicU8::new(0)),
            wake_notify: Arc::new(tokio::sync::Notify::new()),
            handles: StdMutex::new(Vec::new()),
        };
        assert_eq!(watcher.next_event(10), PushEvent::Timeout);
        watcher.stop();
        assert_eq!(watcher.next_event(100), PushEvent::Stopped);
    }

    #[test]
    fn regional_registry_follows_web_origin() {
        assert_eq!(push_registry("https://www.icloud.com"), courier::REGISTRY);
        assert_eq!(
            push_registry("https://www.icloud.com.cn"),
            courier::REGIONAL_REGISTRY
        );
    }
}
