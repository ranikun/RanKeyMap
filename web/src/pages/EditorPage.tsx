import { useEffect, useMemo, useState } from 'react';
import {
  Alert,
  Button,
  Divider,
  Form,
  Input,
  Space,
  Switch,
  Tag,
  Tooltip
} from '@arco-design/web-react';
import {
  IconArrowLeft,
  IconCamera,
  IconCheckCircle,
  IconCommand,
  IconDownload,
  IconRefresh,
  IconSave
} from '@arco-design/web-react/icon';
import { Modal } from '@arco-design/web-react';
import type { AppState } from '../api/types';
import { invoke } from '../api/bridge';
import { run } from '../utils/run';
import { toDevicePoint } from '../utils/coordinates';

interface Props {
  state: AppState;
  setPage: (page: string) => void;
}

interface Shot {
  url: string;
  width: number;
  height: number;
}

interface EditorForm {
  name: string;
  key: number;
  x: string;
  y: string;
  count: string;
  interval: string;
  enabled: boolean;
}

export default function EditorPage({ state, setPage }: Props) {
  const [form, setForm] = useState<EditorForm>(() => fromEditor(state));
  const [shot, setShot] = useState<Shot | null>(null);
  const [capturing, setCapturing] = useState(false);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    setForm(fromEditor(state));
  }, [state.editor.isNew, state.editor.editingId, state.editor.name]);

  useEffect(() => {
    if (state.editor.virtualKey > 0) {
      setForm((current) => ({ ...current, key: state.editor.virtualKey }));
    }
  }, [state.editor.virtualKey]);

  useEffect(() => {
    if (!state.screenshot.available) {
      setShot(null);
      return;
    }

    let cancelled = false;
    (async () => {
      try {
        const data = await invoke<Shot & { version: number }>('screenshot.get');
        if (!cancelled && data?.url) {
          setShot({ url: data.url, width: data.width, height: data.height });
        }
      } catch {
        // The bridge reports the error through state/notification.
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [state.screenshot.available, state.screenshot.version]);

  const keyDisplay = useMemo(() => {
    if (form.key <= 0) return '未绑定';
    return keyName(form.key);
  }, [form.key]);

  const captureScreenshot = async () => {
    setBusy(true);
    try {
      const ok = await run<boolean>('screenshot.capture');
      if (!ok) return;

      const data = await invoke<Shot & { version: number }>('screenshot.get');
      if (data?.url) {
        setShot({ url: data.url, width: data.width, height: data.height });
      }
    } catch {
      // The bridge reports capture errors through the toast channel.
    } finally {
      setBusy(false);
    }
  };

  const captureKey = async () => {
    setCapturing(true);
    try {
      await run('mapping.captureKey', null, 30_000);
    } finally {
      setCapturing(false);
    }
  };

  const save = async () => {
    setBusy(true);
    try {
      const result = await run<boolean>('mapping.save', {
        name: form.name,
        virtualKey: form.key,
        x: form.x,
        y: form.y,
        count: form.count,
        intervalMs: form.interval,
        enabled: form.enabled
      });
      if (result) {
        setPage('mappings');
      }
    } finally {
      setBusy(false);
    }
  };

  const onImageClick = (event: React.MouseEvent<HTMLImageElement>) => {
    if (!shot) return;
    const rect = event.currentTarget.getBoundingClientRect();
    const point = toDevicePoint(event.clientX, event.clientY, rect, shot.width, shot.height);
    if (!point) return;
    setForm((current) => ({
      ...current,
      x: String(point.x),
      y: String(point.y)
    }));
  };

  const marker = shot && Number(form.x) >= 0 && Number(form.y) >= 0
    ? {
        left: `${(Number(form.x) / shot.width) * 100}%`,
        top: `${(Number(form.y) / shot.height) * 100}%`
      }
    : null;

  return (
    <div className="page-inner">
      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 16 }}>
        <div>
          <Button
            type="text"
            icon={<IconArrowLeft />}
            style={{ paddingLeft: 0, marginBottom: 6 }}
            onClick={() => {
              run('mapping.cancel');
              setPage('mappings');
            }}
          >
            返回映射
          </Button>
          <h2 style={{ margin: 0, fontSize: 21, fontWeight: 680 }}>{state.editor.headerText}</h2>
          <div className="muted" style={{ marginTop: 5, fontSize: 12 }}>
            在截图上点击选择目标坐标，然后捕获键盘按键。
          </div>
        </div>
        <Space>
          <Button
            icon={<IconRefresh />}
            onClick={() => {
              const profile = state.profiles.find((item) => item.id === state.activeProfileId);
              Modal.confirm({
                title: '按比例换算坐标',
                content: profile?.referenceWidth && state.screenshot.available
                  ? `将把 ${profile.name} 的坐标从 ${profile.referenceText} 换算到 ${state.screenshot.width}×${state.screenshot.height}。`
                  : '将记录当前截图分辨率作为方案校准尺寸。',
                okText: '换算',
                cancelText: '取消',
                onOk: async () => {
                  await run('mapping.rescale');
                }
              });
            }}
          >
            按比例换算
          </Button>
          <Button icon={<IconDownload />} onClick={() => run('screenshot.save')}>
            保存截图
          </Button>
        </Space>
      </div>

      {state.editor.hasValidationError && (
        <Alert type="error" content={state.editor.validationError} showIcon />
      )}
      {state.screenshot.available && state.screenshot.width > 0 && state.screenshot.height > 0 &&
        state.devices.find((device) => device.serial === state.selectedDeviceSerial) &&
        (state.devices.find((device) => device.serial === state.selectedDeviceSerial)!.screenWidth !== state.screenshot.width ||
          state.devices.find((device) => device.serial === state.selectedDeviceSerial)!.screenHeight !== state.screenshot.height) && (
          <Alert
            type="warning"
            showIcon
            content={`当前屏幕尺寸 ${state.devices.find((device) => device.serial === state.selectedDeviceSerial)!.screenText} 与截图 ${state.screenshot.info} 不同。旋转屏幕后请重新截图，或使用“按比例换算”。`}
          />
        )}

      <div className="two-column editor-columns">
        <section className="panel">
          <div className="panel-head">
            <div>
              <div className="panel-title">设备截图</div>
              <div className="panel-hint">
                {state.screenshot.available ? `${state.screenshot.info} · 点击画面取点` : '尚未截取屏幕'}
              </div>
            </div>
            <Button
              type="primary"
              icon={<IconCamera />}
              loading={busy}
              onClick={captureScreenshot}
            >
              截取屏幕
            </Button>
          </div>

          {shot ? (
            <div className="screenshot-stage">
              <div style={{ position: 'relative', display: 'inline-block', maxWidth: '100%' }}>
                <img
                  src={shot.url}
                  alt="Android 设备截图"
                  onClick={onImageClick}
                  draggable={false}
                  style={{ display: 'block', maxWidth: '100%', maxHeight: 540, width: 'auto', height: 'auto' }}
                />
                {marker && (
                  <>
                    <div className="screenshot-crosshair-x" style={{ top: marker.top }} />
                    <div className="screenshot-crosshair-y" style={{ left: marker.left }} />
                    <div className="screenshot-marker" style={{ left: marker.left, top: marker.top }} />
                  </>
                )}
              </div>
            </div>
          ) : (
            <div className="empty-block" style={{ minHeight: 300 }}>
              <IconCamera />
              <div style={{ fontWeight: 600, color: 'var(--color-text-2)' }}>截取一张设备屏幕</div>
              <div style={{ fontSize: 11.5, lineHeight: 1.7 }}>
                截图只用于坐标编辑，运行期间不会持续传输画面。
              </div>
              <Button type="primary" icon={<IconCamera />} loading={busy} onClick={captureScreenshot}>
                截取当前设备
              </Button>
            </div>
          )}
          <div className="muted" style={{ marginTop: 10, fontSize: 10.5, lineHeight: 1.6 }}>
            坐标保存为截图原始像素；点击位置会按显示尺寸自动换算。
          </div>
        </section>

        <section className="panel">
          <div className="panel-head">
            <div>
              <div className="panel-title">映射参数</div>
              <div className="panel-hint">单键触发；坐标和按键必须同时有效。</div>
            </div>
            <Tag color={form.enabled ? 'green' : 'gray'}>{form.enabled ? '启用' : '禁用'}</Tag>
          </div>

          <Form layout="vertical">
            <Form.Item label="映射名称" required>
              <Input
                value={form.name}
                onChange={(value) => setForm((current) => ({ ...current, name: value }))}
                maxLength={40}
                placeholder="例如：技能 1"
              />
            </Form.Item>

            <Form.Item label="键盘按键" required>
              <div style={{ display: 'flex', gap: 8 }}>
                <Input
                  value={keyDisplay}
                  readOnly
                  prefix={<IconCommand />}
                  style={{ flex: 1 }}
                />
                <Button loading={capturing} onClick={captureKey}>
                  {capturing ? '请按键…' : '捕获按键'}
                </Button>
              </div>
            </Form.Item>

            <div className="form-grid">
              <Form.Item label="X 坐标">
                <Input
                  value={form.x}
                  onChange={(value) => setForm((current) => ({ ...current, x: value }))}
                  suffix="px"
                />
              </Form.Item>
              <Form.Item label="Y 坐标">
                <Input
                  value={form.y}
                  onChange={(value) => setForm((current) => ({ ...current, y: value }))}
                  suffix="px"
                />
              </Form.Item>
              <Form.Item label="触发次数">
                <Input
                  value={form.count}
                  onChange={(value) => setForm((current) => ({ ...current, count: value }))}
                  suffix="次"
                />
              </Form.Item>
              <Form.Item label="点击间隔">
                <Input
                  value={form.interval}
                  onChange={(value) => setForm((current) => ({ ...current, interval: value }))}
                  suffix="ms"
                />
              </Form.Item>
            </div>

            <div className="form-row">
              <div className="form-row-copy">
                <div className="form-row-title">启用此映射</div>
                <div className="form-row-desc">禁用后保留配置，但不会触发。</div>
              </div>
              <Switch
                checked={form.enabled}
                onChange={(checked) => setForm((current) => ({ ...current, enabled: checked }))}
              />
            </div>
          </Form>

          <Divider style={{ margin: '16px 0' }} />
          <Space>
            <Button type="primary" icon={<IconSave />} loading={busy} onClick={save}>
              {state.editor.saveButtonText}
            </Button>
            <Button
              onClick={() => {
                run('mapping.cancel');
                setPage('mappings');
              }}
            >
              取消
            </Button>
          </Space>
          <div className="muted" style={{ marginTop: 10, fontSize: 10.5, lineHeight: 1.6 }}>
            点击“捕获按键”后按下键盘上的目标键；Esc 取消。修饰键不能作为触发键。
          </div>
        </section>
      </div>
    </div>
  );
}

function fromEditor(state: AppState): EditorForm {
  return {
    name: state.editor.name,
    key: state.editor.virtualKey,
    x: state.editor.xText,
    y: state.editor.yText,
    count: state.editor.countText,
    interval: state.editor.intervalText,
    enabled: state.editor.enabled
  };
}

function keyName(vk: number): string {
  if (vk >= 0x70 && vk <= 0x87) return `F${vk - 0x6f}`;
  if (vk >= 0x30 && vk <= 0x39) return String.fromCharCode(vk);
  if (vk >= 0x41 && vk <= 0x5a) return String.fromCharCode(vk);
  if (vk >= 0x60 && vk <= 0x69) return `Num ${vk - 0x60}`;
  const names: Record<number, string> = {
    0x08: 'Backspace', 0x09: 'Tab', 0x0d: 'Enter', 0x1b: 'Esc', 0x20: 'Space',
    0x21: 'Page Up', 0x22: 'Page Down', 0x23: 'End', 0x24: 'Home',
    0x25: '←', 0x26: '↑', 0x27: '→', 0x28: '↓', 0x2d: 'Insert', 0x2e: 'Delete',
    0x5d: 'Menu', 0x6a: 'Num *', 0x6b: 'Num +', 0x6d: 'Num -', 0x6e: 'Num .', 0x6f: 'Num /',
    0x90: 'Num Lock', 0x91: 'Scroll Lock', 0xba: ';', 0xbb: '=', 0xbc: ',', 0xbd: '-',
    0xbe: '.', 0xbf: '/', 0xc0: '`', 0xdb: '[', 0xdc: '\\', 0xdd: ']', 0xde: "'"
  };
  return names[vk] ?? `VK 0x${vk.toString(16)}`;
}
