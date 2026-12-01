import { Channel, invoke } from '@tauri-apps/api/core';
import { checkCancelled, HubError, type ExecutorTarget } from './contract';

export type PublicConfig = {
  endpointId: string; configurationId: string; apiKeyRef: string; model: string;
  keyAvailable: boolean; credentialSource: 'session' | 'environment' | 'unavailable'; streaming: boolean; toolCalls: boolean;
  structuredOutput: boolean; continuation: boolean;
};
export type NativeHttpRequest = {
  requestId: string; endpointId: string; apiKeyRef: string; path: 'responses'; body: Record<string, unknown>;
};
export type Transport = (request: NativeHttpRequest, signal?: AbortSignal) => AsyncIterable<Uint8Array>;
type NativeEvent = { kind: 'chunk'; bytes: number[] } | { kind: 'error'; code: string; message: string } | { kind: 'end' };

export const getPublicConfig = () => invoke<PublicConfig>('public_config');
export type CredentialStatus = { available: boolean; source: PublicConfig['credentialSource'] };
export const setSessionKey = (apiKeyRef: string, secret: string) => invoke<CredentialStatus>('set_session_api_key', { apiKeyRef, secret });
export const clearSessionKey = (apiKeyRef: string) => invoke<CredentialStatus>('clear_session_api_key', { apiKeyRef });
export const readSource = (relativePath: string) => invoke<string>('read_source', { relativePath });
export const targetFor = (config: PublicConfig): ExecutorTarget => ({
  endpointId: config.endpointId, configurationId: config.configurationId, model: config.model,
});

export const nativeTransport: Transport = async function* (request, signal) {
  checkCancelled(signal);
  const queue: NativeEvent[] = [];
  let wake: (() => void) | undefined;
  const push = (event: NativeEvent) => { queue.push(event); wake?.(); wake = undefined; };
  const channel = new Channel<NativeEvent>();
  channel.onmessage = push;
  await invoke('register_request', { requestId: request.requestId });
  let registered = true;
  const cancel = () => {
    if (registered) void invoke('cancel_request', { requestId: request.requestId }).catch(() => {});
  };
  signal?.addEventListener('abort', cancel, { once: true });
  try {
    checkCancelled(signal);
    const operation = invoke('stream_request', { request, onEvent: channel }).catch(() => {
      push({ kind: 'error', code: 'NETWORK_FAILED', message: 'Cầu nối native không hoàn tất yêu cầu' });
      push({ kind: 'end' });
    });
    for (;;) {
      if (!queue.length) await new Promise<void>(resolve => { wake = resolve; });
      const event = queue.shift();
      if (!event) continue;
      if (event.kind === 'end') break;
      if (event.kind === 'error') throw new HubError(event.code, event.message);
      yield new Uint8Array(event.bytes);
    }
    await operation;
  } finally {
    signal?.removeEventListener('abort', cancel);
    cancel(); registered = false;
  }
};
