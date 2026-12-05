import { useCallback, useEffect, useRef, useState } from "react";
import { Channel, invoke } from "@tauri-apps/api/core";
import { Terminal } from "@xterm/xterm";
import { FitAddon } from "@xterm/addon-fit";

type TerminalPanelProps = {
  cwd: string | null;
  command: string | null;
  theme: "dark" | "light";
  onReady: (write: (command: string) => void) => void;
};

// Keep the terminal in sync with the app's semantic palette instead of a fixed dark canvas.
const TERMINAL_THEMES = {
  dark: {
    background: "#0b1220", foreground: "#d7e3f4", cursor: "#6ea8fe",
    selectionBackground: "rgba(110, 168, 254, .32)",
    black: "#0b1220", red: "#f87171", green: "#6ee7b7", yellow: "#ffc23d",
    blue: "#6ea8fe", magenta: "#c4b5fd", cyan: "#67e8f9", white: "#f2f0eb",
    brightBlack: "#66707c", brightRed: "#fca5a5", brightGreen: "#a7f3d0",
    brightYellow: "#fde68a", brightBlue: "#93c5fd", brightMagenta: "#ddd6fe",
    brightCyan: "#a5f3fc", brightWhite: "#ffffff",
  },
  light: {
    background: "#f8fafc", foreground: "#1e3a5f", cursor: "#0d6efd",
    selectionBackground: "rgba(13, 110, 253, .18)",
    black: "#1e3a5f", red: "#b42318", green: "#067647", yellow: "#8a6100",
    blue: "#0d6efd", magenta: "#6941c6", cyan: "#0e7490", white: "#f8fafc",
    brightBlack: "#5e6773", brightRed: "#b42318", brightGreen: "#067647",
    brightYellow: "#8a6100", brightBlue: "#0d6efd", brightMagenta: "#6941c6",
    brightCyan: "#0e7490", brightWhite: "#0f1419",
  },
} as const;

export default function TerminalPanel({ cwd, command, theme, onReady }: TerminalPanelProps) {
  const hostRef = useRef<HTMLDivElement>(null);
  const terminalRef = useRef<Terminal | null>(null);
  const fitRef = useRef<FitAddon | null>(null);
  const sessionRef = useRef<string | null>(null);
  const pendingCommandRef = useRef<string | null>(null);

  const writeCommand = useCallback((value: string) => {
    if (sessionRef.current) {
      void invoke("terminal_write", {
        id: sessionRef.current,
        data: encodeBase64(value),
      });
    }
  }, []);

  useEffect(() => {
    onReady(writeCommand);
  }, [onReady, writeCommand]);

  useEffect(() => {
    if (!hostRef.current || !cwd) return;
    const terminal = new Terminal({
      cursorBlink: true,
      fontSize: 14,
      fontFamily: "Cascadia Code, Consolas, monospace",
      theme: TERMINAL_THEMES[theme],
      convertEol: false,
    });
    const fit = new FitAddon();
    terminal.loadAddon(fit);
    terminal.open(hostRef.current);
    terminalRef.current = terminal;
    fitRef.current = fit;
    fit.fit();

    let active = true;
    const dataChannel = new Channel<string>((data) => {
      terminal.write(decodeBase64(data));
    });
    const exitChannel = new Channel<void>(() => {
      terminal.writeln("\r\n[terminal exited]");
    });
    void invoke<string>("terminal_open", {
      cwd,
      cols: terminal.cols,
      rows: terminal.rows,
      dataChannel,
      exitChannel,
    }).then((id) => {
      if (!active) {
        void invoke("terminal_close", { id });
        return;
      }
      sessionRef.current = id;
      terminal.writeln("Deck terminal ready. Type a command or use Shell on an environment.");
      if (pendingCommandRef.current) {
        const pending = pendingCommandRef.current;
        pendingCommandRef.current = null;
        void invoke("terminal_write", { id, data: encodeBase64(pending) });
      }
    });
    const inputDisposable = terminal.onData((data) => {
      if (sessionRef.current) {
        void invoke("terminal_write", {
          id: sessionRef.current,
          data: encodeBase64(data),
        });
      }
    });
    const resizeObserver = new ResizeObserver(() => {
      fit.fit();
      if (sessionRef.current) {
        void invoke("terminal_resize", {
          id: sessionRef.current,
          cols: terminal.cols,
          rows: terminal.rows,
        });
      }
    });
    resizeObserver.observe(hostRef.current);

    return () => {
      active = false;
      resizeObserver.disconnect();
      inputDisposable.dispose();
      if (sessionRef.current) {
        void invoke("terminal_close", { id: sessionRef.current });
      }
      terminal.dispose();
    };
  }, [cwd]);

  // Theme changes must not recreate the terminal: that would kill the running shell session.
  useEffect(() => {
    const terminal = terminalRef.current;
    if (terminal) terminal.options.theme = TERMINAL_THEMES[theme];
  }, [theme]);

  useEffect(() => {
    if (!command) return;
    if (sessionRef.current) {
      writeCommand(command);
    } else {
      pendingCommandRef.current = command;
    }
  }, [command, writeCommand]);

  return <div className="terminal-host" ref={hostRef} />;
}

function encodeBase64(value: string): string {
  const bytes = new TextEncoder().encode(value);
  let binary = "";
  bytes.forEach((byte) => { binary += String.fromCharCode(byte); });
  return btoa(binary);
}

function decodeBase64(value: string): string {
  const binary = atob(value);
  const bytes = Uint8Array.from(binary, (character) => character.charCodeAt(0));
  return new TextDecoder().decode(bytes);
}
