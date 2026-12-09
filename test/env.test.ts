import { describe, expect, it } from "vitest";
import { missingEnv, parseEnvEntries } from "../src/core/env";
import { expandEnv } from "../src/core/paths";

/** Like what Raycast passes to extension commands on Windows: a handful of variables, no SystemRoot. */
const RAYCAST: NodeJS.ProcessEnv = {
  HOME: "C:\\Users\\someone",
  PATH: "C:\\Windows\\system32;C:\\tools",
  TEMP: "C:\\Users\\someone\\AppData\\Local\\Temp\\raycast",
  SUPPORT_PATH: "C:\\Users\\someone\\AppData\\Local\\Raycast\\extensions\\grove",
  NODE_ENV: "production",
};

/** The user's own environment, as the Rust helper returns it. */
const USER_ENTRIES = [
  "=C:=C:\\src",
  "SystemRoot=C:\\Windows",
  "Path=C:\\Windows\\system32;C:\\Users\\someone\\bin",
  "TEMP=C:\\Users\\someone\\AppData\\Local\\Temp",
  "LOCALAPPDATA=C:\\Users\\someone\\AppData\\Local",
  "APPDATA=C:\\Users\\someone\\AppData\\Roaming",
  "ProgramFiles=C:\\Program Files",
  "ODD=a=b",
  "EMPTY=",
];

describe("parsing environment entries", () => {
  it("splits at the first = and skips entries without a name", () => {
    expect(parseEnvEntries(USER_ENTRIES)).toEqual({
      SystemRoot: "C:\\Windows",
      Path: "C:\\Windows\\system32;C:\\Users\\someone\\bin",
      TEMP: "C:\\Users\\someone\\AppData\\Local\\Temp",
      LOCALAPPDATA: "C:\\Users\\someone\\AppData\\Local",
      APPDATA: "C:\\Users\\someone\\AppData\\Roaming",
      ProgramFiles: "C:\\Program Files",
      ODD: "a=b",
      EMPTY: "",
    });
    expect(parseEnvEntries(["", "=", "noequals"])).toEqual({});
  });
});

describe("filling in the environment", () => {
  const user = parseEnvEntries(USER_ENTRIES);

  it("adds what Raycast left out and keeps Raycast's own values", () => {
    expect(missingEnv(RAYCAST, user, "win32")).toEqual({
      SystemRoot: "C:\\Windows",
      LOCALAPPDATA: "C:\\Users\\someone\\AppData\\Local",
      APPDATA: "C:\\Users\\someone\\AppData\\Roaming",
      ProgramFiles: "C:\\Program Files",
      ODD: "a=b",
      EMPTY: "",
    });
  });

  it("compares names case-insensitively on Windows only", () => {
    expect(Object.keys(missingEnv({ path: "x" }, { PATH: "y", Path: "z" }, "win32"))).toEqual([]);
    expect(Object.keys(missingEnv({}, { Path: "y", PATH: "z" }, "win32"))).toEqual(["Path"]);
    expect(missingEnv({ PATH: "x" }, { Path: "y" }, "darwin")).toEqual({ Path: "y" });
  });

  it("fills in variables that are there but undefined, and skips names starting with =", () => {
    expect(missingEnv({ APPDATA: undefined }, { APPDATA: "a", "=C:": "C:\\" }, "win32")).toEqual({ APPDATA: "a" });
  });

  it("lets %VAR% that Raycast left out expand", () => {
    const rule = "%LOCALAPPDATA%\\Programs\\Tool\\tool.exe";
    expect(expandEnv(rule, { platform: "win32", env: RAYCAST })).toBe(rule);
    const env = { ...RAYCAST, ...missingEnv(RAYCAST, user, "win32") };
    expect(expandEnv(rule, { platform: "win32", env })).toBe(
      "C:\\Users\\someone\\AppData\\Local\\Programs\\Tool\\tool.exe",
    );
    expect(expandEnv("%temp%", { platform: "win32", env })).toBe(RAYCAST.TEMP);
  });
});
