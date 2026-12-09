//! Native helpers for Grove on Windows, called from TypeScript through Raycast's Rust support
//! (`import { … } from "rust:../../rust"`): each call runs this program once with the function
//! name as its argument and the JSON-encoded arguments on stdin.

mod env;
mod program;
mod vs;

use std::time::Duration;

use raycast_rust_macros::raycast;
use serde::Serialize;

#[derive(Serialize)]
struct SolutionSwitch {
    window: Option<u64>,
    notes: String,
}

/// Finds the running Visual Studio that has `path` open and brings its main window to the
/// front. `window` is that window's handle, or missing when no Visual Studio has the solution
/// open. `notes` says what was seen and tried, for grove.log.
#[raycast]
fn switch_to_solution(path: String) -> Result<SolutionSwitch, String> {
    let mut notes = Vec::new();
    let found = vs::find_open_solution(&path, &mut notes).map_err(|e| e.to_string())?;
    let window = found.inspect(|&window| {
        vs::activate(window, &mut notes);
    });
    Ok(SolutionSwitch {
        window,
        notes: notes.join("; "),
    })
}

/// Brings `window` to the front again if it is no longer there. Returns what was tried, or
/// nothing when it was still in front.
#[raycast]
fn ensure_foreground(window: u64) -> String {
    if vs::is_foreground(window) {
        return String::new();
    }
    let mut notes = Vec::new();
    vs::activate(window, &mut notes);
    notes.join("; ")
}

/// The user's own environment variables, as "NAME=value": what Windows sets up for a new logon
/// (system and user variables, profile folders, SystemRoot and the rest). Raycast starts
/// extensions with only a few of them, and the programs Grove starts need the others.
#[raycast]
fn user_environment() -> Result<Vec<String>, String> {
    env::user_environment().map_err(|e| e.to_string())
}

/// Brings the main window of the running program named `program` ("Fork.exe") to the front,
/// waiting up to `timeout_ms` for it to have one. Returns what was found and tried, for grove.log.
#[raycast]
fn bring_program_to_front(program: String, timeout_ms: u64) -> String {
    let mut notes = Vec::new();
    match program::find_main_window(&program, Duration::from_millis(timeout_ms)) {
        Some(window) => {
            notes.push(format!("window {window}"));
            vs::activate(window, &mut notes);
        }
        None => notes.push(format!("no window after {timeout_ms} ms")),
    }
    notes.join("; ")
}
