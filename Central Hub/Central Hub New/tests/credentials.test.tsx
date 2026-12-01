// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { CredentialSettings, type credentialBridge } from '../src/CredentialSettings';
import { config } from './helpers';

let host: HTMLDivElement, root: Root;
beforeEach(() => {
  (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
  // Node 26 has an undefined global Web Storage accessor; use the real jsdom stores.
  const dom = (globalThis as unknown as { jsdom: { window: Window } }).jsdom.window;
  Object.defineProperty(globalThis, 'localStorage', { configurable: true, value: dom.localStorage });
  Object.defineProperty(globalThis, 'sessionStorage', { configurable: true, value: dom.sessionStorage });
  window.localStorage.clear(); window.sessionStorage.clear();
  host = document.createElement('div'); document.body.append(host); root = createRoot(host);
});
afterEach(async () => { await act(async () => root.unmount()); host.remove(); });

it('K1: password is transient, cleared after acceptance, absent from DOM diagnostics and browser storage', async () => {
  const secret = 'dummy-ui-session-only';
  const bridge: typeof credentialBridge = {
    setSessionKey: vi.fn(async () => ({ available: true, source: 'session' as const })),
    clearSessionKey: vi.fn(async () => ({ available: false, source: 'unavailable' as const })),
    getPublicConfig: vi.fn(async () => ({ ...config, credentialSource: 'session' as const })),
  };
  const onConfig = vi.fn();
  await act(async () => root.render(<CredentialSettings config={config} onConfig={onConfig} disabled={false} bridge={bridge} />));
  const input = host.querySelector('input')!;
  expect(input.type).toBe('password'); input.value = secret;
  await act(async () => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });
  expect(bridge.setSessionKey).toHaveBeenCalledWith(config.apiKeyRef, secret);
  expect(input.value).toBe(''); expect(host.outerHTML).not.toContain(secret); expect(host.textContent).not.toContain(secret);
  expect(window.localStorage.length).toBe(0); expect(window.sessionStorage.length).toBe(0); expect(window.location.href).not.toContain(secret);
  expect(onConfig).toHaveBeenCalledWith(expect.objectContaining({ credentialSource: 'session' }));
});

it('K4: forgetting refreshes status and explains that environment credentials remain', async () => {
  const bridge: typeof credentialBridge = {
    setSessionKey: vi.fn(), clearSessionKey: vi.fn(async () => ({ available: true, source: 'environment' as const })),
    getPublicConfig: vi.fn(async () => ({ ...config, credentialSource: 'environment' as const })),
  };
  const onConfig = vi.fn();
  await act(async () => root.render(<CredentialSettings config={{ ...config, credentialSource: 'session' }} onConfig={onConfig} disabled={false} bridge={bridge} />));
  await act(async () => { host.querySelector<HTMLButtonElement>('button[type="button"]')!.click(); });
  expect(bridge.clearSessionKey).toHaveBeenCalledWith(config.apiKeyRef);
  expect(onConfig).toHaveBeenCalledWith(expect.objectContaining({ keyAvailable: true, credentialSource: 'environment' }));
  expect(host.textContent).toContain('Biến môi trường');
});

it('native errors are never rendered verbatim and accepted input clears even when refresh fails', async () => {
  const secret = 'dummy-do-not-render';
  const bridge: typeof credentialBridge = {
    setSessionKey: vi.fn(async () => ({ available: true, source: 'session' as const })), clearSessionKey: vi.fn(),
    getPublicConfig: vi.fn(async () => { throw new Error(secret); }),
  };
  await act(async () => root.render(<CredentialSettings config={config} onConfig={() => {}} disabled={false} bridge={bridge} />));
  const input = host.querySelector('input')!; input.value = secret;
  await act(async () => { host.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); });
  expect(input.value).toBe(''); expect(host.outerHTML).not.toContain(secret);
});
