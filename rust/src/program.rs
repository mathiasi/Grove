//! A running program's main window, found by the program's file name. For programs that hand a
//! request to the instance that is already running (Fork does), which Windows then keeps from
//! coming to the front by itself.

use std::path::Path;
use std::thread::sleep;
use std::time::{Duration, Instant};

use windows::core::{BOOL, PWSTR};
use windows::Win32::Foundation::{CloseHandle, HWND, LPARAM};
use windows::Win32::System::Threading::{
    OpenProcess, QueryFullProcessImageNameW, PROCESS_NAME_WIN32, PROCESS_QUERY_LIMITED_INFORMATION,
};
use windows::Win32::UI::WindowsAndMessaging::{
    EnumWindows, GetWindow, GetWindowLongW, GetWindowTextLengthW, GetWindowThreadProcessId,
    IsWindowVisible, GWL_EXSTYLE, GW_OWNER, WS_EX_TOOLWINDOW,
};

const POLL_INTERVAL: Duration = Duration::from_millis(100);

/// The frontmost main window of a process whose file name is `program` (any case), waiting up
/// to `timeout` for one to appear: a program that is only starting has none yet.
pub fn find_main_window(program: &str, timeout: Duration) -> Option<u64> {
    let wanted = program.to_lowercase();
    let started = Instant::now();
    loop {
        if let Some(window) = main_window_of(&wanted) {
            return Some(window);
        }
        if started.elapsed() >= timeout {
            return None;
        }
        sleep(POLL_INTERVAL);
    }
}

fn main_window_of(program: &str) -> Option<u64> {
    let mut windows: Vec<HWND> = Vec::new();
    unsafe {
        // Top-level windows, frontmost first.
        let _ = EnumWindows(
            Some(collect),
            LPARAM(&mut windows as *mut Vec<HWND> as isize),
        );
    }
    windows
        .into_iter()
        .find(|&window| {
            let main = unsafe { is_main_window(window) };
            main && process_file_name(window).as_deref() == Some(program)
        })
        .map(|window| window.0 as usize as u64)
}

unsafe extern "system" fn collect(window: HWND, list: LPARAM) -> BOOL {
    let list = &mut *(list.0 as *mut Vec<HWND>);
    list.push(window);
    true.into()
}

/// Visible, with a title, not owned by another window and not a tool window.
unsafe fn is_main_window(window: HWND) -> bool {
    IsWindowVisible(window).as_bool()
        && GetWindow(window, GW_OWNER).map_or(true, |owner| owner.is_invalid())
        && GetWindowTextLengthW(window) > 0
        && (GetWindowLongW(window, GWL_EXSTYLE) as u32 & WS_EX_TOOLWINDOW.0) == 0
}

/// The lowercase file name of the program that owns `window`.
fn process_file_name(window: HWND) -> Option<String> {
    unsafe {
        let mut pid = 0u32;
        GetWindowThreadProcessId(window, Some(&mut pid as *mut u32));
        if pid == 0 {
            return None;
        }
        let process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid).ok()?;
        let mut buffer = [0u16; 1024];
        let mut size = buffer.len() as u32;
        let result = QueryFullProcessImageNameW(
            process,
            PROCESS_NAME_WIN32,
            PWSTR(buffer.as_mut_ptr()),
            &mut size,
        );
        let _ = CloseHandle(process);
        result.ok()?;
        let path = String::from_utf16_lossy(&buffer[..size as usize]);
        Path::new(&path)
            .file_name()
            .map(|name| name.to_string_lossy().to_lowercase())
    }
}
