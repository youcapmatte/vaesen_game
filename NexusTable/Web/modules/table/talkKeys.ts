/** The push-to-talk keys, apart from the hook so they can be tested without the call. */

export interface PushToTalkSettings {
  /** Speak to the Gamemaster: a KeyboardEvent.code, "Shift"/"Alt"/"Control" for either side, or "Mouse3"/"Mouse4". */
  key: string;
  /** Dictate a note for the log: the Gamemaster takes it in without answering. Same kinds of key. */
  noteKey: string;
  /** Toggle instead of hold. */
  toggle: boolean;
}

/** What a held key is doing: speaking to the Gamemaster, or dictating a note for the log. */
export type TalkMode = "talk" | "note";

export const DEFAULTS: PushToTalkSettings = { key: "Shift", noteKey: "Alt", toggle: false };

export const MODIFIERS = ["Shift", "Alt", "Control"];

export function keyLabel(code: string) {
  if (code === "Backquote") return "§ / `";
  if (code === "Control") return "Ctrl";
  if (code === "Mouse3") return "Mouse back";
  if (code === "Mouse4") return "Mouse forward";
  if (code.startsWith("Key")) return code.slice(3);
  if (code.startsWith("Digit")) return code.slice(5);
  return code;
}

/** Whether a key or mouse code is the chosen key: "Shift" is either Shift, and so on. */
export function isKey(chosen: string, code: string) {
  return code === chosen || (MODIFIERS.includes(chosen) && (code === `${chosen}Left` || code === `${chosen}Right`));
}

/** Which mode a pressed code starts, if any. The talk key wins if both are set to the same key. */
export function modeFor(settings: PushToTalkSettings, code: string): TalkMode | undefined {
  if (isKey(settings.key, code)) return "talk";
  if (isKey(settings.noteKey, code)) return "note";
  return undefined;
}
