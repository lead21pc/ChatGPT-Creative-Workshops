import React, { useEffect, useRef, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { HubRuntime, type TaskState } from './hub';
import { getPublicConfig, nativeTransport, readSource, targetFor, type PublicConfig } from './native';
import { ResponsesApiExecutor } from './responses';
import { SourceStore } from './sources';
import './style.css';
import { CredentialSettings } from './CredentialSettings';

const statusLabel: Record<TaskState['status'], string> = {
  running: 'Đang xử lý', completed: 'Đã hoàn tất', cancelled: 'Đã hủy', failed: 'Bị chặn hoặc thất bại', incomplete: 'Chưa hoàn tất',
};
type Reply = { prompt: string; text: string; task?: TaskState };

function App() {
  const [config, setConfig] = useState<PublicConfig>();
  const [runtime, setRuntime] = useState<HubRuntime>();
  const [startupError, setStartupError] = useState('');
  const [prompt, setPrompt] = useState('');
  const [replies, setReplies] = useState<Reply[]>([]);
  const [running, setRunning] = useState(false);
  const [, refresh] = useState(0);
  const controller = useRef<AbortController | null>(null);
  const end = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    let mounted = true;
    void (async () => {
      try {
        const settings = await getPublicConfig();
        const sources = new SourceStore(readSource);
        await sources.loadCore();
        if (mounted) {
          setConfig(settings);
          setRuntime(new HubRuntime(sources, new ResponsesApiExecutor(settings, nativeTransport), targetFor(settings)));
        }
      } catch { if (mounted) setStartupError('Không kết nối được nguồn hoặc cầu nối native. Hãy mở bằng ứng dụng Tauri và kiểm tra cấu hình local.'); }
    })();
    return () => { mounted = false; controller.current?.abort(); };
  }, []);
  useEffect(() => { end.current?.scrollIntoView({ behavior: 'smooth', block: 'end' }); }, [replies]);

  async function send() {
    if (!runtime || !config?.keyAvailable || !prompt.trim() || running) return;
    const text = prompt;
    setPrompt(''); setRunning(true);
    const abort = new AbortController(); controller.current = abort;
    setReplies(previous => [...previous, { prompt: text, text: '' }]);
    const update = (delta: string, reset = false) => setReplies(previous => previous.map((r, i) =>
      i === previous.length - 1 ? { ...r, text: reset ? delta : r.text + delta } : r));
    try {
      const task = await runtime.run(text, abort.signal, { text: update, changed: () => refresh(n => n + 1) });
      setReplies(previous => previous.map((r, i) => i === previous.length - 1 ? { ...r, task: { ...task } } : r));
    } catch { setStartupError('Không bắt đầu được tác vụ. Trạng thái chưa được xác nhận thành công.'); }
    finally { setRunning(false); controller.current = null; }
  }

  const core = runtime?.sources.core;
  const task = runtime?.session.currentTask;
  return <div className="app-shell">
    <aside className="sidebar">
      <div className="brand"><span className="brand-mark">H</span><div><strong>Central Hub</strong><small>Không gian làm việc local</small></div></div>
      <div className="sidebar-section"><span className="eyebrow">NGUỒN HIỆN HÀNH</span>
        {core ? <div className="source-list">
          <div><span>CI</span><b>{core.ci.version}</b></div><div><span>Router</span><b>{core.router.version}</b></div>
          <div><span>Architecture</span><b>{core.architecture.version}</b></div><div><span>Catalog</span><b>{core.catalog.version}</b></div>
        </div> : <p className="muted">Đang đọc nguồn…</p>}
      </div>
      <div className="sidebar-section"><span className="eyebrow">PHẠM VI LƯỢT HIỆN TẠI</span>
        {!task?.portions.length ? <p className="muted">Chuyên môn được chọn theo từng yêu cầu.</p> : task.portions.map(p => <div className="portion" key={p.portionId}>
          <strong>{p.scope}</strong>
          <span>{p.status === 'blocked' ? 'Bị chặn' : p.status === 'ready' ? 'Đã kiểm phạm vi' : 'Đang chọn lá'}</span>
          {p.selections.map(s => <small key={s.packageId}>{s.packageId.replace('HUB-PKG-', '')}{s.leafIds.length ? ` · ${s.leafIds.map(l => l.replace('HUB-', '')).join(', ')}` : ''}</small>)}
          {p.reason && <p>{p.reason}</p>}
        </div>)}
      </div>
      <div className="sidebar-footer"><span className="dot" />Một phiên · lịch sử trong bộ nhớ<p>Nguồn cũ được giữ nguyên. Không có công cụ ghi tệp hoặc tìm kiếm bên ngoài.</p></div>
    </aside>
    <main>
      <header><div><span className="eyebrow">CENTRAL HUB NEW</span><h1>Cùng làm rõ điều bạn cần.</h1></div><span className="badge">Bản local đầu tiên</span></header>
      <section className="connection" aria-label="Cấu hình mô hình">
        <span className={`connection-icon ${config?.keyAvailable ? 'ready' : ''}`} />
        <div><strong>{config ? config.model : 'Đang khởi tạo'}</strong><small>{config ? `${config.endpointId} · Responses API · tiếp nối tự quản lý` : 'Đọc cấu hình native và nguồn Hub'}</small></div>
        <span>{config ? config.keyAvailable ? 'Có khóa ở native' : 'Chưa có khóa API' : 'Đang kiểm tra'}</span>
      </section>
      <div className="executor-settings"><label htmlFor="executor">Chế độ mô hình</label><select id="executor" defaultValue="api" disabled={running}>
        <option value="api">API · Responses</option><option value="cli" disabled>CLI · Codex 0.160.1 — bị chặn</option>
      </select><p>Codex CLI chưa đáp ứng giới hạn đích gửi khóa của Hub nên chưa được bật.</p></div>
      {startupError && <div className="notice error" role="alert">{startupError}</div>}
      {config && <CredentialSettings config={config} onConfig={setConfig} disabled={running} />}
      <section className="conversation" aria-live="polite" aria-label="Hội thoại">
        {!replies.length && <div className="welcome"><div className="welcome-symbol">↗</div><h2>Bắt đầu từ một câu hỏi.</h2><p>Nêu mục tiêu, dữ liệu bạn có và điều cần giữ nguyên. Hub sẽ đọc nguồn phù hợp với từng phần việc.</p><div className="examples"><button onClick={() => setPrompt('Phân tích cơ chế khiến một ứng dụng bị treo khi xử lý tác vụ dài. Nêu các giả thuyết và cách phân biệt.')}>Phân tích một cơ chế</button><button onClick={() => setPrompt('Phân tích cách dựng phim tạo cảm giác căng thẳng. Kiểm tra phiên bản và số dòng của nguồn chuyên môn bạn dùng qua công cụ local.')}>Kiểm tra nguồn chuyên môn</button></div></div>}
        {replies.map((reply, i) => <article className="exchange" key={i}>
          <div className="user-label">BẠN</div><p className="user-prompt">{reply.prompt}</p>
          <div className="assistant-label"><span className="mini-mark">H</span> CENTRAL HUB <span>{reply.task ? statusLabel[reply.task.status] : 'Đang xử lý'}</span></div>
          <div className="answer">{reply.text || (reply.task ? 'Chưa có nội dung trả lời hoàn chỉnh.' : 'Đang đọc yêu cầu và điều phối…')}</div>
          {reply.task?.error && <p className="task-error" role="status">{reply.task.error}</p>}
        </article>)}<div ref={end} />
      </section>
      <footer className="composer-area"><form onSubmit={event => { event.preventDefault(); void send(); }}>
        <label htmlFor="prompt">Yêu cầu của bạn</label>
        <textarea id="prompt" value={prompt} onChange={event => setPrompt(event.target.value)} placeholder="Bạn muốn tìm hiểu hoặc xử lý điều gì?" rows={3} disabled={running}
          onKeyDown={event => { if ((event.ctrlKey || event.metaKey) && event.key === 'Enter') { event.preventDefault(); void send(); } }} />
        <div className="composer-actions"><small>{running ? 'Có thể hủy trước hành động tiếp theo.' : 'Ctrl + Enter để gửi · Không lưu hội thoại xuống đĩa'}</small>
          {running ? <button type="button" className="cancel" onClick={() => controller.current?.abort()}>Hủy tác vụ</button> : <button type="submit" className="send" disabled={!runtime || !config?.keyAvailable || !prompt.trim()}>Gửi yêu cầu <span>↑</span></button>}
        </div>
      </form>
      {runtime && <details className="diagnostics"><summary>Dấu vết local</summary><p>{runtime.session.conversationLog.length} item trong nhật ký · {runtime.sources.loaded.size} nguồn đã đọc · {runtime.session.conversationLog.filter(i => i.type === 'tool_result').length} kết quả công cụ</p><p>Đây là dấu vết cấu trúc, không chứng minh mô hình tuân thủ ngữ nghĩa hoặc đã nghiên cứu bên ngoài.</p></details>}
      </footer>
    </main>
  </div>;
}

createRoot(document.getElementById('root')!).render(<React.StrictMode><App /></React.StrictMode>);
