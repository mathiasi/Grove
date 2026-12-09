//! The user's environment as Windows sets it up for a new logon: the system and user variables
//! from the registry (expanded) and the profile folders, with nothing inherited from the process
//! that started this one. Raycast starts extensions with only a few variables.

use std::ffi::c_void;
use std::ptr;

use windows::Win32::Foundation::{CloseHandle, HANDLE, MAX_PATH};
use windows::Win32::Security::{TOKEN_DUPLICATE, TOKEN_IMPERSONATE, TOKEN_QUERY};
use windows::Win32::System::Environment::{CreateEnvironmentBlock, DestroyEnvironmentBlock};
use windows::Win32::System::SystemInformation::GetSystemWindowsDirectoryW;
use windows::Win32::System::Threading::{GetCurrentProcess, OpenProcessToken};

/// The variables, as "NAME=value", for the user this process runs as.
pub fn user_environment() -> windows::core::Result<Vec<String>> {
    ensure_system_folders();
    unsafe {
        let mut token = HANDLE::default();
        OpenProcessToken(
            GetCurrentProcess(),
            TOKEN_QUERY | TOKEN_DUPLICATE | TOKEN_IMPERSONATE,
            &mut token,
        )?;
        let mut block: *mut c_void = ptr::null_mut();
        let created = CreateEnvironmentBlock(&mut block, Some(token), false);
        let _ = CloseHandle(token);
        created?;
        let units = block as *const u16;
        let entries = parse_block(std::slice::from_raw_parts(units, block_len(units)));
        let _ = DestroyEnvironmentBlock(block);
        Ok(entries)
    }
}

/// CreateEnvironmentBlock copies SystemRoot and SystemDrive from this process's own environment.
/// Without them it leaves both out and %SystemRoot% unexpanded in windir, ComSpec and the like,
/// and Raycast passes on neither. Both say where Windows is installed.
fn ensure_system_folders() {
    if std::env::var_os("SystemRoot").is_some() && std::env::var_os("SystemDrive").is_some() {
        return;
    }
    let mut buffer = [0u16; MAX_PATH as usize];
    let len = unsafe { GetSystemWindowsDirectoryW(Some(&mut buffer)) } as usize;
    if len == 0 || len >= buffer.len() {
        return;
    }
    let root = String::from_utf16_lossy(&buffer[..len]);
    // This program runs once per call, so changing its own environment affects nothing else.
    if std::env::var_os("SystemRoot").is_none() {
        std::env::set_var("SystemRoot", &root);
    }
    if std::env::var_os("SystemDrive").is_none() {
        if let Some(drive) = root.get(..2).filter(|d| d.ends_with(':')) {
            std::env::set_var("SystemDrive", drive);
        }
    }
}

/// The length of an environment block in UTF-16 units, up to and including the empty string
/// that ends it.
///
/// # Safety
/// `units` points to a block of NUL-terminated strings that ends with an empty one.
unsafe fn block_len(units: *const u16) -> usize {
    let mut len = 0;
    loop {
        let start = len;
        while *units.add(len) != 0 {
            len += 1;
        }
        len += 1;
        if len - start == 1 {
            return len;
        }
    }
}

/// The "NAME=value" strings of a block. Entries whose name starts with "=" (the per-drive
/// current folders cmd keeps) are left out: they are not variables to pass on.
fn parse_block(units: &[u16]) -> Vec<String> {
    units
        .split(|&u| u == 0)
        .take_while(|entry| !entry.is_empty())
        .map(String::from_utf16_lossy)
        .filter(|entry| entry.find('=').is_some_and(|i| i > 0))
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn block(entries: &[&str]) -> Vec<u16> {
        let mut units: Vec<u16> = entries
            .iter()
            .flat_map(|e| e.encode_utf16().chain([0]))
            .collect();
        units.push(0);
        units
    }

    #[test]
    fn parses_entries_and_skips_drive_folders() {
        let units = block(&["=C:=C:\\src", "Path=C:\\a;C:\\b", "Empty=", "X=a=b"]);
        assert_eq!(unsafe { block_len(units.as_ptr()) }, units.len());
        assert_eq!(parse_block(&units), ["Path=C:\\a;C:\\b", "Empty=", "X=a=b"]);
        assert!(parse_block(&block(&[])).is_empty());
    }

    /// Also run it with SystemRoot and SystemDrive left out of the environment, as Raycast does.
    #[test]
    fn reads_the_users_environment() {
        let entries = user_environment().expect("CreateEnvironmentBlock");
        let value = |name: &str| {
            entries.iter().find_map(|e| {
                let (n, v) = e.split_once('=')?;
                n.eq_ignore_ascii_case(name).then_some(v)
            })
        };
        for name in [
            "SystemRoot",
            "Path",
            "APPDATA",
            "LOCALAPPDATA",
            "USERPROFILE",
        ] {
            assert!(value(name).is_some(), "{name} missing");
        }
        for name in ["windir", "ComSpec"] {
            let v = value(name).unwrap_or_default();
            assert!(!v.is_empty() && !v.contains('%'), "{name}={v}");
        }
    }
}
