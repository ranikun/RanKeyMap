import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import {
  Alert,
  Button,
  Divider,
  Form,
  Input,
  Radio,
  Space,
  Switch,
  Tag,
  Tooltip
} from '@arco-design/web-react';
import {
  IconCheckCircle,
  IconFolder,
  IconInfoCircle,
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
  systemTheme: 'dark' | 'light';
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

export default function SettingsPage({ state, themeMode, systemTheme, setThemeMode }: Props) {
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
              <div>
                <div className="panel-title">ADB 工具链</div>
                <div className="panel-hint">留空时依次查找程序目录、Android SDK 与 PATH。</div>
              </div>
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
            <div className="muted" style={{ marginTop: 12, fontSize: 10.5, lineHeight: 1.7, wordBreak: 'break-all' }}>
              {state.adbSource}
            </div>
          </section>

          <section className="panel">
            <div className="panel-title">权限与游戏兼容</div>
            <div className="panel-hint" style={{ marginTop: 5 }}>
              腾讯游戏常以管理员权限运行；标准权限下 Windows 会阻止低层键盘钩子。
            </div>
            <div className="form-row" style={{ marginTop: 10 }}>
              <div className="form-row-copy">
                <div className="form-row-title">当前权限</div>
                <div className="form-row-desc">需要时通过 UAC 以管理员身份重启。</div>
              </div>
              <Tag color={state.isElevated ? 'green' : 'orange'}><IconLock style={{ marginRight: 4 }} />{state.elevationText}</Tag>
            </div>
            <Button
              long
              icon={<IconSettings />}
              disabled={state.isElevated}
              style={{ marginTop: 10 }}
              onClick={() => run('app.restartAdmin')}
            >
              {state.isElevated ? '已是管理员权限' : '以管理员身份重启'}
            </Button>

            <div className="form-row" style={{ marginTop: 12 }}>
              <div className="form-row-copy">
                <div className="form-row-title">仅用 Raw Input（游戏兼容）</div>
                <div className="form-row-desc">游戏屏蔽 WH_KEYBOARD_LL 时使用；可触发映射，但不拦截原键。重新开始监听后生效。</div>
              </div>
              <Switch checked={state.settings.rawInputOnly} onChange={(checked) => update('rawInputOnly', checked)} />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">拦截已映射按键</div>
                <div className="form-row-desc">低层钩子生效时阻止按键继续传给前台窗口。</div>
              </div>
              <Switch checked={state.settings.suppressMappedKeys} onChange={(checked) => update('suppressMappedKeys', checked)} />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">忽略模拟按键</div>
                <div className="form-row-desc">忽略 SendKeys / 自动化产生的按键；Raw Input 无法区分来源。</div>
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
                <div className="form-row-desc">毫秒；0 表示不限制。长按仍只触发一次。</div>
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
                <div className="form-row-desc">记录 ADB 命令与耗时，便于排查连接问题。</div>
              </div>
              <Switch checked={state.settings.verboseLogging} onChange={(checked) => update('verboseLogging', checked)} />
            </div>
            <Divider style={{ margin: '12px 0' }} />
            <Space wrap>
              <Button size="small" icon={<IconFolder />} onClick={() => run('logs.open')}>打开日志目录</Button>
              <Button size="small" icon={<IconFolder />} onClick={() => run('config.open')}>打开配置目录</Button>
            </Space>
            <div className="mono muted" style={{ marginTop: 10, fontSize: 10.5, lineHeight: 1.8, wordBreak: 'break-all' }}>
              <div>{state.configPath}</div>
              <div>{state.logDirectory}</div>
            </div>
          </section>

          <section className="panel">
            <div className="panel-title">桌面与主题</div>
            <div className="form-row" style={{ marginTop: 8 }}>
              <div className="form-row-copy">
                <div className="form-row-title">主题</div>
                <div className="form-row-desc">
                  跟随系统会随 Windows 亮/暗模式自动切换；当前系统为
                  {systemTheme === 'dark' ? '深色' : '浅色'}。
                </div>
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
                <div className="form-row-desc">监听继续运行；完全退出请使用托盘菜单。</div>
              </div>
              <Switch checked={state.settings.minimizeToTray} onChange={(checked) => update('minimizeToTray', checked)} />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">启动时最小化</div>
                <div className="form-row-desc">配合 --autostart 可开机后直接隐藏到托盘。</div>
              </div>
              <Switch checked={state.settings.startMinimized} onChange={(checked) => update('startMinimized', checked)} />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title" style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                  退出时结束 ADB 服务
                  <Tooltip content="控制退出 RanKeyMap 时是否执行 adb kill-server。关闭后 adb.exe 会继续留在后台，可能被其他 ADB 工具复用，也会继续占用 5037 端口。">
                    <span style={{ display: 'inline-flex', cursor: 'help', color: 'var(--color-text-3)' }}>
                      <IconInfoCircle style={{ fontSize: 13 }} />
                    </span>
                  </Tooltip>
                </div>
                <div className="form-row-desc">默认开启；关闭后退出程序会保留 adb server。</div>
              </div>
              <Switch checked={state.settings.killAdbOnExit} onChange={(checked) => update('killAdbOnExit', checked)} />
            </div>
            <Alert
              type="info"
              showIcon
              style={{ marginTop: 12 }}
              content="RanKeyMap 仅用于你拥有或获授权调试的设备。"
            />
          </section>

          <section className="panel">
            <div className="panel-title">全局快捷键</div>
            <div className="form-row" style={{ marginTop: 8 }}>
              <div className="form-row-copy">
                <div className="form-row-title">开始 / 暂停监听</div>
                <div className="form-row-desc">
                  点击输入框后按下单键或组合键；支持普通键组合（如 A+B）及 Ctrl / Alt / Shift 组合，不支持 Win 键，顺序不影响识别。
                </div>
              </div>
              <HotkeyRecorder
                value={state.settings.hotkeyToggle}
                onChange={(value) => update('hotkeyToggle', value)}
              />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">停止监听</div>
                <div className="form-row-desc">全局生效，窗口隐藏到托盘时仍可使用。</div>
              </div>
              <HotkeyRecorder
                value={state.settings.hotkeyStop}
                onChange={(value) => update('hotkeyStop', value)}
              />
            </div>
            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">使用 Windows 原生通知</div>
                <div className="form-row-desc">
                  快捷键触发时通过 Windows 通知中心提示；关闭后只在程序窗口内显示 Toast。
                </div>
              </div>
              <Switch
                checked={state.settings.useNativeHotkeyToast}
                onChange={(checked) => update('useNativeHotkeyToast', checked)}
              />
            </div>
            <div className="form-hint">
              支持单键（F8）或普通键组合（A+B），也可叠加 Ctrl/Alt/Shift；Win 键及包含 Win 的组合不可用。录制期间会临时停用全局快捷键。
            </div>
          </section>

          <section className="panel">
            <div className="panel-title">关于</div>
            <div className="panel-hint" style={{ marginTop: 6 }}>
              RanKeyMap / ADB KeyMap {state.version} · {state.build}
            </div>
            <div className="muted" style={{ marginTop: 5, fontSize: 10.5 }}>
              UI: React + Arco Design · 平台: Windows 10/11 · 无投屏、无 Root
            </div>
            <Space size={6} style={{ marginTop: 10 }}>
              <Button size="small" icon={<IconCheckCircle />} onClick={() => run('adb.test')}>检测 ADB</Button>
              <Button size="small" onClick={() => run('app.openConfig')}>配置目录</Button>
            </Space>
          </section>
        </div>
      </div>
    </div>
  );
}
