import { isKey, keyLabel, modeFor } from "./talkKeys";

describe("the push-to-talk keys", () => {
  const settings = { key: "Shift", noteKey: "Alt", toggle: false };

  it("are Shift to speak to the Gamemaster and Alt to log a note, either side of the keyboard", () => {
    expect(modeFor(settings, "ShiftLeft")).toBe("talk");
    expect(modeFor(settings, "ShiftRight")).toBe("talk");
    expect(modeFor(settings, "AltLeft")).toBe("note");
    expect(modeFor(settings, "AltRight")).toBe("note");
    expect(modeFor(settings, "KeyA")).toBeUndefined();
  });

  it("match an ordinary key or mouse button exactly", () => {
    expect(isKey("Backquote", "Backquote")).toBe(true);
    expect(isKey("KeyT", "KeyTLeft")).toBe(false);
    expect(modeFor({ ...settings, key: "Mouse3" }, "Mouse3")).toBe("talk");
  });

  it("let talking win when both are set to the same key", () => {
    expect(modeFor({ ...settings, noteKey: "Shift" }, "ShiftLeft")).toBe("talk");
  });

  it("are named as on the keyboard", () => {
    expect(keyLabel("Shift")).toBe("Shift");
    expect(keyLabel("Control")).toBe("Ctrl");
  });
});
