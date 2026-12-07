"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { useTablePresence } from "@/common/client/signalr/useTable";
import { DEFAULTS, isKey, keyLabel, modeFor, MODIFIERS, type PushToTalkSettings, type TalkMode } from "./talkKeys";

export type { PushToTalkSettings, TalkMode };

// v2: the talk key became Shift and the note key arrived; settings saved under the old key would keep the old talk key.
const SETTINGS_KEY = "nexus.pushToTalk.v2";

export { isKey, keyLabel, modeFor };

function load(): PushToTalkSettings {
  try {
    const raw = window.localStorage.getItem(SETTINGS_KEY);
    return raw ? { ...DEFAULTS, ...(JSON.parse(raw) as PushToTalkSettings) } : DEFAULTS;
  } catch {
    return DEFAULTS;
  }
}

function isTyping(target: EventTarget | null) {
  const element = target as HTMLElement | null;
  return Boolean(element && (element.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(element.tagName)));
}

/**
 * Talking to the Gamemaster: hold the talk key (or press it once in toggle mode) to speak to it, or the note key to
 * dictate a note it logs without answering. Only while this tab has focus, a browser limit. The table sees who is
 * talking (hub); onStart/onEnd open and close the Gamemaster's turn in the call (LiveKit RPC), so only this speech
 * reaches it.
 */
export function usePushToTalk(handlers?: { onStart?: (mode: TalkMode) => void; onEnd?: (mode: TalkMode) => void }) {
  const { setPushToTalk } = useTablePresence();
  const [settings, setSettings] = useState<PushToTalkSettings>(DEFAULTS);
  const [active, setActive] = useState<TalkMode>();
  const activeRef = useRef<TalkMode | undefined>(undefined);
  const handlersRef = useRef(handlers);
  handlersRef.current = handlers;

  useEffect(() => setSettings(load()), []);

  const set = useCallback((mode: TalkMode | undefined) => {
    const previous = activeRef.current;
    if (previous === mode) return;
    activeRef.current = mode;
    setActive(mode);
    setPushToTalk(Boolean(mode));
    if (previous) handlersRef.current?.onEnd?.(previous);
    if (mode) handlersRef.current?.onStart?.(mode);
  }, [setPushToTalk]);

  useEffect(() => {
    const down = (code: string, event: Event) => {
      const mode = modeFor(settings, code);
      if (!mode) {
        // Another key while a modifier is held is a shortcut (Shift+Tab, Alt+Tab), not speech.
        const modifier = MODIFIERS.some((m) => isKey(m, code));
        if (!settings.toggle && activeRef.current && !modifier) set(undefined);
        return;
      }
      event.preventDefault();
      // One at a time: the other key does nothing while one is held.
      if (activeRef.current && activeRef.current !== mode) return;
      if (settings.toggle) set(activeRef.current ? undefined : mode);
      else set(mode);
    };
    const up = (code: string, event: Event) => {
      const mode = modeFor(settings, code);
      if (!mode) return;
      // Letting go of Alt alone would otherwise move focus to the browser's menu.
      event.preventDefault();
      if (!settings.toggle && activeRef.current === mode) set(undefined);
    };

    const onKeyDown = (e: KeyboardEvent) => !e.repeat && !isTyping(e.target) && down(e.code, e);
    const onKeyUp = (e: KeyboardEvent) => up(e.code, e);
    const onMouseDown = (e: MouseEvent) => e.button >= 3 && down(`Mouse${e.button}`, e);
    const onMouseUp = (e: MouseEvent) => e.button >= 3 && up(`Mouse${e.button}`, e);
    // Letting go outside the tab never fires keyup: stop talking when the tab loses focus.
    const onBlur = () => !settings.toggle && set(undefined);

    window.addEventListener("keydown", onKeyDown);
    window.addEventListener("keyup", onKeyUp);
    window.addEventListener("mousedown", onMouseDown);
    window.addEventListener("mouseup", onMouseUp);
    window.addEventListener("blur", onBlur);
    return () => {
      window.removeEventListener("keydown", onKeyDown);
      window.removeEventListener("keyup", onKeyUp);
      window.removeEventListener("mousedown", onMouseDown);
      window.removeEventListener("mouseup", onMouseUp);
      window.removeEventListener("blur", onBlur);
    };
  }, [settings, set]);

  // Leaving the table while talking.
  useEffect(() => () => set(undefined), [set]);

  const save = useCallback((next: PushToTalkSettings) => {
    setSettings(next);
    try {
      window.localStorage.setItem(SETTINGS_KEY, JSON.stringify(next));
    } catch {
      // Kept for this visit only.
    }
  }, []);

  return { active, talking: Boolean(active), settings, save };
}
