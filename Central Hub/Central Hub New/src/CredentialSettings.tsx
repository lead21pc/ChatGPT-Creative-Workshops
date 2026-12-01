import React, { useRef, useState } from 'react';
import { clearSessionKey, getPublicConfig, setSessionKey, type PublicConfig } from './native';

export const credentialBridge = { setSessionKey, clearSessionKey, getPublicConfig };

export function CredentialSettings({ config, onConfig, disabled, bridge = credentialBridge }: {
  config: PublicConfig; onConfig: (config: PublicConfig) => void; disabled: boolean; bridge?: typeof credentialBridge;
}) {
  const input = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState('');
  async function submit(event: React.FormEvent) {
    event.preventDefault();
    if (!input.current?.value || busy || disabled) return;
    setBusy(true); setNotice('');
    let accepted = false;
    try {
      await bridge.setSessionKey(config.apiKeyRef, input.current.value);
      accepted = true;
      input.current.value = '';
      onConfig(await bridge.getPublicConfig());
      setNotice('Đã nhận khóa cho phiên ứng dụng này.');
    } catch { setNotice(accepted ? 'Native đã nhận khóa và ô nhập đã được xóa, nhưng chưa làm mới được trạng thái. Hãy mở lại ứng dụng nếu cần.' : 'Không nhận được khóa. Kiểm tra giá trị và binding endpoint; khóa không được ghi vào thông báo lỗi.'); }
    finally { setBusy(false); }
  }
  async function forget() {
    setBusy(true); setNotice('');
    try {
      await bridge.clearSessionKey(config.apiKeyRef);
      if (input.current) input.current.value = '';
      onConfig(await bridge.getPublicConfig());
      setNotice('Đã quên khóa của phiên. Biến môi trường, nếu có, vẫn được giữ nguyên.');
    } catch { setNotice('Không xác nhận được việc quên khóa.'); }
    finally { setBusy(false); }
  }
  return <details className="credential-settings"><summary>Khóa API · {config.credentialSource === 'session' ? 'Trong phiên ứng dụng' : config.credentialSource === 'environment' ? 'Từ biến môi trường' : 'Chưa có khóa'}</summary>
    <p>Khóa nhập tại đây chỉ được giữ trong bộ nhớ native sau khi nhận. Đóng ứng dụng sẽ quên khóa.</p>
    <form onSubmit={event => { void submit(event); }} autoComplete="off">
      <label htmlFor="session-key">Khóa API cho {config.endpointId}</label>
      <input ref={input} id="session-key" type="password" autoComplete="off" spellCheck={false} autoCapitalize="none" disabled={disabled || busy} />
      <div className="key-actions"><button type="submit" disabled={disabled || busy}>Dùng cho phiên này</button>
        <button type="button" onClick={() => void forget()} disabled={disabled || busy || config.credentialSource !== 'session'}>Quên khóa phiên</button></div>
    </form>
    {notice && <p role="status">{notice}</p>}
  </details>;
}
