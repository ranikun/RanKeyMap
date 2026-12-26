import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import {
  Button,
  Divider,
  Form,
  Input,
  Radio,
  Space,
  Switch,
  Tag
} from '@arco-design/web-react';
import {
  IconFolder,
  IconLock,
  IconRefresh,
  IconSave,
  IconSettings
} from '@arco-design/web-react/icon';
import type { AppState } from '../api/types';
import { invoke } from '../api/bridge';
import { run } from '../utils/run';

interface Props {
  state: AppState;
  themeMode: 'system' | 'dark' | 'light';
  setThemeMode: (mode: 'system' | 'dark' | 'light') => void;
}

const keyNames: Record<string, string> = {
  Space: 'Space',
  Enter: 'Enter',
  Escape: 'Esc',
  Tab: 'Tab',
  Backspace: 'Backspace',
  Delete: 'Delete',
  Insert: 'Insert',
  Home: 'Home',
  End: 'End',
  PageUp: 'PageUp',
  PageDown: 'PageDown',
  ArrowUp: 'Up',
  ArrowDown: 'Down',
  ArrowLeft: 'Left',
  ArrowRight: 'Right'
};

function keyFromEvent(event: KeyboardEvent<HTMLInputElement>): string | null {
  const code = event.code;

  if (/^Key[A-Z]$/.test(code)) {
    return code.slice(3);
  }
  if (/^Digit[0-9]$/.test(code)) {
    return code.slice(5);
  }
  if (/^F([1-9]|1[0-9]|2[0-4])$/.test(code)) {
    return code;
  }
  return keyNames[code] ?? null;
}

function HotkeyRecorder({
  value,
  onChange
}: {
  value: string;
  onChange: (value: string) => Promise<unknown> | void;
}) {
  const [capturing, setCapturing] = useState(false);
  const [error, setError] = useState('');
  const pressed = useRef<Set<string>>(new Set());
  const recorded = useRef<Set<string>>(new Set());
  const modifiers = useRef<Set<string>>(new Set());

  const reset = () => {
    pressed.current.clear();
    recorded.current.clear();
    modifiers.current.clear();
  };

  const suspend = () => {
    void invoke('hotkeys.suspend').catch(() => undefined);
  };

  const resume = () => {
    void invoke('hotkeys.resume').catch(() => undefined);
  };

  const begin = () => {
    reset();
    setCapturing(true);
    setError('');
    suspend();
  };

  const cancel = () => {
    reset();
    setCapturing(false);
    setError('');
    resume();
  };

  const commit = async () => {
    const orderedModifiers = ['Ctrl', 'Alt', 'Shift'].filter((item) => modifiers.current.has(item));
    const orderedKeys = [...recorded.current].sort();
    if (orderedKeys.length === 0) {
      return;
    }

    const formatted = [...orderedModifiers, ...orderedKeys].join('+');
    setCapturing(false);
    setError('');
    reset();
    try {
      await onChange(formatted);
    } finally {
      resume();
      (document.activeElement as HTMLElement | null)?.blur();
    }
  };

  const handleKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (!capturing) return;

    event.preventDefault();
    event.stopPropagation();

    if (event.key === 'Escape' && !event.ctrlKey && !event.altKey && !event.shiftKey) {
      cancel();
      return;
    }

    if (event.metaKey) {
      setError('快捷键不能包含 Win 键');
      return;
    }

    if (event.key === 'Control') {
      modifiers.current.add('Ctrl');
      return;
    }
    if (event.key === 'Alt') {
      modifiers.current.add('Alt');
      return;
    }
    if (event.key === 'Shift') {
      modifiers.current.add('Shift');
      return;
    }
    if (event.key === 'Meta') {
      setError('快捷键不能包含 Win 键');
      return;
    }

    const key = keyFromEvent(event);
    if (!key) {
      setError('不支持此按键');
      return;
    }

    setError('');
    recorded.current.add(key);
    pressed.current.add(key);
  };

  const handleKeyUp = (event: KeyboardEvent<HTMLInputElement>) => {
    if (!capturing) return;

    event.preventDefault();
    event.stopPropagation();

    if (['Control', 'Alt', 'Shift', 'Meta'].includes(event.key)) {
      return;
    }

    const key = keyFromEvent(event);
    if (!key) return;

    pressed.current.delete(key);
    if (pressed.current.size === 0 && recorded.current.size > 0) {
      void commit();
    }
  };

  return (
    <div className="hotkey-recorder">
      <Input
        readOnly
        value={capturing ? '请按下单键或组合键…' : value}
        placeholder="点击后按单键或组合键"
        onFocus={begin}
        onBlur={cancel}
        onKeyDown={handleKeyDown}
        onKeyUp={handleKeyUp}
        style={{ width: 230 }}
      />
      <Button
        size="small"
        onClick={() => {
          reset();
          setCapturing(false);
          setError('');
          onChange('');
          resume();
        }}
      >
        清除
      </Button>
      {error && <span className="hotkey-error">{error}</span>}
    </div>
  );
}

export default function SettingsPage({ state, themeMode, setThemeMode }: Props) {
  const [adbPath, setAdbPath] = useState(state.settings.adbPath);
  const [interval, setIntervalValue] = useState(String(state.settings.minTriggerIntervalMs));

  useEffect(() => {
    setAdbPath(state.settings.adbPath);
  }, [state.settings.adbPath]);

  useEffect(() => {
    setIntervalValue(String(state.settings.minTriggerIntervalMs));
  }, [state.settings.minTriggerIntervalMs]);

  const update = (key: string, value: unknown) => run('settings.update', { key, value });

  return (
    <div className="page-inner">
      <div className="two-column">
        <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
          <section className="panel">
            <div className="panel-head">
              <div className="panel-title">ADB 工具链</div>
              <Tag color={state.adbReady ? 'green' : 'red'}>{state.adbVersion || '未就绪'}</Tag>
            </div>
            <Form layout="vertical">
              <Form.Item label="adb.exe 路径">
                <Input
                  value={adbPath}
                  onChange={setAdbPath}
                  placeholder="自动检测，或填写完整路径"
                />
              </Form.Item>
            </Form>
            <Space wrap>
              <Button
                icon={<IconSave />}
                type="primary"
                onClick={async () => {
                  await update('adbPath', adbPath.trim());
                  await run('adb.test');
                }}
              >
                保存并检测
              </Button>
              <Button icon={<IconFolder />} onClick={() => run('adb.browse')}>浏览…</Button>
              <Button icon={<IconRefresh />} onClick={() => run('adb.restart')}>重启 ADB</Button>
            </Space>
            <div className="meta-text" style={{ marginTop: 16, wordBreak: 'break-all' }}>
              {state.adbSource}
            </div>
          </section>

          <section className="panel">
            <div className="panel-title">权限与游戏兼容</div>
            <div className="form-row" style={{ marginTop: 8 }}>
              <div className="form-row-copy">
                <div className="form-row-title">当前权限</div>
              </div>
              <Tag color={state.isElevated ? 'green' : 'orange'}><IconLock style={{ marginRight: 8 }} />{state.elevationText}</Tag>
            </div>
            <Button
              long
              icon={<IconSettings />}
              disabled={state.isElevated}
              style={{ marginTop: 8 }}
              onClick={() => run('app.restartAdmin')}
            >
              {state.isElevated ? '已是管理员权限' : '以管理员身份重启'}
            </Button>

            <div className="form-row" style={{ marginTop: 16 }}>
              <div className="form-row-copy">
                <div className="form-row-title">仅用 Raw Input（游戏兼容）</div>
              </div>
              <Switch checked={state.settings.rawInputOnly} onChange={(checked) => update('rawInputOnly', checked)} />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">拦截已映射按键</div>
              </div>
              <Switch checked={state.settings.suppressMappedKeys} onChange={(checked) => update('suppressMappedKeys', checked)} />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">忽略模拟按键</div>
              </div>
              <Switch checked={state.settings.ignoreInjectedKeys} onChange={(checked) => update('ignoreInjectedKeys', checked)} />
            </div>
          </section>
        </div>

        <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
          <section className="panel">
            <div className="panel-title">触发与日志</div>
            <div className="form-row" style={{ marginTop: 8 }}>
              <div className="form-row-copy">
                <div className="form-row-title">同键最小触发间隔</div>
              </div>
              <Input
                value={interval}
                onChange={setIntervalValue}
                onBlur={() => {
                  const value = Number(interval);
                  if (Number.isInteger(value) && value >= 0) {
                    update('minTriggerIntervalMs', value);
                  }
                }}
                style={{ width: 100 }}
                suffix="ms"
              />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">详细日志</div>
              </div>
              <Switch checked={state.settings.verboseLogging} onChange={(checked) => update('verboseLogging', checked)} />
            </div>
            <Divider style={{ margin: '16px 0' }} />
            <Space wrap>
              <Button size="small" icon={<IconFolder />} onClick={() => run('logs.open')}>打开日志目录</Button>
              <Button size="small" icon={<IconFolder />} onClick={() => run('config.open')}>打开配置目录</Button>
            </Space>
            <div className="mono meta-text" style={{ marginTop: 8, lineHeight: 1.8, wordBreak: 'break-all' }}>
              <div>{state.configPath}</div>
              <div>{state.logDirectory}</div>
            </div>
          </section>

          <section className="panel">
            <div className="panel-title">桌面与主题</div>
            <div className="form-row" style={{ marginTop: 8 }}>
              <div className="form-row-copy">
                <div className="form-row-title">主题</div>
              </div>
              <Radio.Group
                type="button"
                value={themeMode}
                onChange={(value) => setThemeMode(value as 'system' | 'dark' | 'light')}
                options={[
                  { label: '跟随系统', value: 'system' },
                  { label: '深色', value: 'dark' },
                  { label: '浅色', value: 'light' }
                ]}
              />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">关闭窗口时最小化到托盘</div>
              </div>
              <Switch checked={state.settings.minimizeToTray} onChange={(checked) => update('minimizeToTray', checked)} />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">启动时最小化</div>
              </div>
              <Switch checked={state.settings.startMinimized} onChange={(checked) => update('startMinimized', checked)} />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">
                  退出时结束 ADB 服务
                </div>
              </div>
              <Switch checked={state.settings.killAdbOnExit} onChange={(checked) => update('killAdbOnExit', checked)} />
            </div>
          </section>

          <section className="panel">
            <div className="panel-title">全局快捷键</div>
            <div className="form-row" style={{ marginTop: 8 }}>
              <div className="form-row-copy">
                <div className="form-row-title">开始 / 暂停监听</div>
              </div>
              <HotkeyRecorder
                value={state.settings.hotkeyToggle}
                onChange={(value) => update('hotkeyToggle', value)}
              />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">停止监听</div>
              </div>
              <HotkeyRecorder
                value={state.settings.hotkeyStop}
                onChange={(value) => update('hotkeyStop', value)}
              />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">使用 Windows 原生通知</div>
              </div>
              <Switch
                checked={state.settings.useNativeHotkeyToast}
                onChange={(checked) => update('useNativeHotkeyToast', checked)}
              />
            </div>
          </section>
        </div>
      </div>
    </div>
  );
}
