import { useEffect, useRef } from 'react';
import { Button, Space, Tag } from '@arco-design/web-react';
import {
  IconDelete,
  IconFolder,
  IconPause,
  IconPlayArrow,
  IconStop
} from '@arco-design/web-react/icon';
import type { AppState, LogDto } from '../api/types';
import { run } from '../utils/run';

interface Props {
  state: AppState;
  setPage: (page: string) => void;
}

const stateColor: Record<string, string> = {
  Running: 'green',
  Paused: 'orange',
  Stopped: 'gray'
};

const levelColor: Record<string, string> = {
  Debug: 'gray',
  Info: 'arcoblue',
  Success: 'green',
  Warning: 'orange',
  Error: 'red'
};

export default function RunPage({ state, setPage }: Props) {
  const logRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (logRef.current) {
      logRef.current.scrollTop = logRef.current.scrollHeight;
    }
  }, [state.logs.length]);

  const selected = state.devices.find((device) => device.serial === state.selectedDeviceSerial);
  const activeProfile = state.profiles.find((profile) => profile.id === state.activeProfileId);

  return (
    <div className="page-inner">
      <section className="run-hero">
        <div>
          <div style={{ display: 'flex', alignItems: 'center', gap: 9, marginBottom: 6 }}>
            <Tag color={stateColor[state.runState] ?? 'gray'}>{state.runStateTitle}</Tag>
            <span className="muted" style={{ fontSize: 11 }}>{state.runStateDescription}</span>
          </div>
          <h2>{state.runState === 'Running' ? '键盘映射正在运行' : state.runState === 'Paused' ? '监听已暂停' : '准备开始'}</h2>
          <p>
            {selected ? `${selected.displayName} · ${selected.connectionText}` : '尚未选择设备'}
            {'  ·  '}
            {activeProfile ? activeProfile.name : '无方案'}
          </p>
        </div>
        <Space size={8} wrap>
          {state.runState === 'Running' ? (
            <Button size="large" icon={<IconPause />} onClick={() => run('run.pause')}>
              暂停
            </Button>
          ) : (
            <Button size="large" type="primary" icon={<IconPlayArrow />} onClick={() => run('run.start')}>
              {state.runState === 'Paused' ? '继续监听' : '开始监听'}
            </Button>
          )}
          <Button size="large" status="danger" icon={<IconStop />} disabled={state.runState === 'Stopped'} onClick={() => run('run.stop')}>
            停止
          </Button>
        </Space>
      </section>

      <div className="stat-strip">
        <div className="stat-cell">
          <div className="stat-label">目标设备</div>
          <div className="stat-value small">{selected?.displayName ?? '未选择'}</div>
        </div>
        <div className="stat-cell">
          <div className="stat-label">启用映射</div>
          <div className="stat-value">{activeProfile?.enabledCount ?? 0}</div>
        </div>
        <div className="stat-cell">
          <div className="stat-label">累计触发</div>
          <div className="stat-value">{state.triggerCount}</div>
        </div>
        <div className="stat-cell">
          <div className="stat-label">最近触发</div>
          <div className="stat-value small">{state.lastTriggerText}</div>
        </div>
      </div>

      <div className="two-column">
        <section className="panel">
          <div className="panel-head">
            <div>
              <div className="panel-title">运行说明</div>
              <div className="panel-hint">监听在后台持续运行，关闭窗口可隐藏到托盘。</div>
            </div>
          </div>
          <div className="form-row">
            <div className="form-row-copy">
              <div className="form-row-title">键盘输入</div>
              <div className="form-row-desc">低层钩子 + Raw Input 双后端；游戏兼容模式可单独启用。</div>
            </div>
            <Tag color="gray">双后端</Tag>
          </div>
          <div className="form-row">
            <div className="form-row-copy">
              <div className="form-row-title">坐标边界</div>
              <div className="form-row-desc">按当前屏幕方向检查，旋转后会自动暂停。</div>
            </div>
            <Tag color="gray">自动保护</Tag>
          </div>
          <div className="form-row">
            <div className="form-row-copy">
              <div className="form-row-title">权限模式</div>
              <div className="form-row-desc">游戏以管理员运行时，可使用管理员模式重启。</div>
            </div>
            <Tag color={state.isElevated ? 'green' : 'orange'}>{state.elevationText}</Tag>
          </div>
          <div style={{ marginTop: 14 }}>
            <Space>
              <Button size="small" onClick={() => setPage('settings')}>打开设置</Button>
              <Button size="small" onClick={() => setPage('mappings')}>映射管理</Button>
            </Space>
          </div>
        </section>

        <section className="panel" style={{ minWidth: 0 }}>
          <div className="panel-head">
            <div>
              <div className="panel-title">实时日志</div>
              <div className="panel-hint">{state.logs.length} 条 · 最近记录在底部</div>
            </div>
            <Space size={4}>
              <Button size="small" icon={<IconFolder />} onClick={() => run('logs.open')} />
              <Button size="small" status="danger" icon={<IconDelete />} onClick={() => run('logs.clear')} />
            </Space>
          </div>
          <div className="log-list" ref={logRef}>
            {state.logs.length === 0 ? (
              <div style={{ padding: 24, textAlign: 'center', color: 'var(--color-text-3)', fontSize: 12 }}>
                暂无日志
              </div>
            ) : (
              state.logs.map((entry, index) => <LogRow key={`${entry.time}-${index}`} entry={entry} />)
            )}
          </div>
        </section>
      </div>
    </div>
  );
}

function LogRow({ entry }: { entry: LogDto }) {
  return (
    <div className="log-row">
      <span className="time">{entry.time}</span>
      <Tag size="small" color={levelColor[entry.level] ?? 'gray'} style={{ width: 42, justifyContent: 'center' }}>
        {entry.levelText}
      </Tag>
      <span className="message">{entry.message}</span>
    </div>
  );
}
