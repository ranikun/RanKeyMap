import { useEffect, useRef } from 'react';
import { Button, Space, Tag, Tooltip } from '@arco-design/web-react';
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
          <div style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 8 }}>
            <Tag color={stateColor[state.runState] ?? 'gray'}>{state.runStateTitle}</Tag>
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
            <div className="panel-title">运行状态</div>
          </div>
          <div className="form-row">
            <div className="form-row-copy">
              <div className="form-row-title">键盘输入</div>
            </div>
            <Tag color="gray">双后端</Tag>
          </div>
          <div className="form-row">
            <div className="form-row-copy">
              <div className="form-row-title">坐标边界</div>
            </div>
            <Tag color="gray">自动保护</Tag>
          </div>
          <div className="form-row">
            <div className="form-row-copy">
              <div className="form-row-title">权限模式</div>
            </div>
            {state.isElevated ? (
              <Tag color="green">{state.elevationText}</Tag>
            ) : (
              <Tooltip content="部分游戏作为焦点运行时，会拦截键盘输入，请手动以管理员权限重启或到设置点击以管理员身份重启">
                <Tag color="orange" style={{ cursor: 'help' }}>{state.elevationText}</Tag>
              </Tooltip>
            )}
          </div>
          <div style={{ marginTop: 16 }}>
            <Space>
              <Button size="small" onClick={() => setPage('settings')}>打开设置</Button>
              <Button size="small" onClick={() => setPage('mappings')}>映射管理</Button>
            </Space>
          </div>
        </section>

        <section className="panel" style={{ minWidth: 0 }}>
          <div className="panel-head">
            <div className="panel-title">实时日志</div>
            <Space size={8}>
              <Tag color="gray">{state.logs.length}</Tag>
              <Button size="small" icon={<IconFolder />} onClick={() => run('logs.open')} />
              <Button size="small" status="danger" icon={<IconDelete />} onClick={() => run('logs.clear')} />
            </Space>
          </div>
          <div className="log-list" ref={logRef}>
            {state.logs.length === 0 ? (
              <div className="empty-hint" style={{ padding: 24, textAlign: 'center' }}>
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
