import { useEffect, useMemo, useState } from 'react';
import {
  Button,
  Divider,
  Form,
  Input,
  Modal,
  Space,
  Switch,
  Tag,
  Tooltip
} from '@arco-design/web-react';
import {
  IconCheckCircle,
  IconDesktop,
  IconLink,
  IconMobile,
  IconPlus,
  IconRefresh,
  IconScan,
  IconSettings,
  IconWifi
} from '@arco-design/web-react/icon';
import { invoke } from '../api/bridge';
import { run } from '../utils/run';
import type { AppState, LanCandidateDto } from '../api/types';

interface Props {
  state: AppState;
  setPage: (page: string) => void;
}

type WirelessForm = {
  host: string;
  port: string;
  pairing: boolean;
  pairingPort: string;
  code: string;
};

const emptyWireless: WirelessForm = {
  host: '',
  port: '5555',
  pairing: false,
  pairingPort: '',
  code: ''
};

export default function DevicePage({ state, setPage }: Props) {
  const [wirelessOpen, setWirelessOpen] = useState(false);
  const [wireless, setWireless] = useState<WirelessForm>(emptyWireless);
  const [wirelessBusy, setWirelessBusy] = useState(false);
  const [tcpipOpen, setTcpipOpen] = useState(false);
  const [tcpip, setTcpip] = useState({ host: '', port: '5555' });
  const [tcpipBusy, setTcpipBusy] = useState(false);
  const [lanOpen, setLanOpen] = useState(false);
  const [lanBusy, setLanBusy] = useState(false);
  const [disconnectOpen, setDisconnectOpen] = useState(false);
  const [disconnectBusy, setDisconnectBusy] = useState(false);

  const selected = state.devices.find((device) => device.serial === state.selectedDeviceSerial) ?? null;

  const openWireless = (candidate?: LanCandidateDto) => {
    if (candidate) {
      setWireless({
        host: candidate.host,
        port: String(candidate.connectPort ?? 5555),
        pairing: Boolean(candidate.pairingPort),
        pairingPort: candidate.pairingPort ? String(candidate.pairingPort) : '',
        code: ''
      });
    } else {
      setWireless(emptyWireless);
    }
    setWirelessOpen(true);
  };

  const openLan = async () => {
    setLanOpen(true);
    setLanBusy(true);
    try {
      await invoke('device.scanLan');
    } finally {
      setLanBusy(false);
    }
  };

  const disconnectDevice = async (restartUsbAdb: boolean) => {
    if (!selected) return;
    setDisconnectBusy(true);
    try {
      const ok = await run<boolean>('device.disconnect', {
        serial: selected.serial,
        restartUsbAdb
      });
      if (ok) {
        setDisconnectOpen(false);
      }
    } finally {
      setDisconnectBusy(false);
    }
  };

  const requestDisconnect = () => {
    if (!selected) return;
    if (selected.connectionKind === 'Wireless') {
      void disconnectDevice(false);
      return;
    }
    setDisconnectOpen(true);
  };

  const connectWireless = async () => {    const port = Number(wireless.port);
    const pairingPort = wireless.pairing ? Number(wireless.pairingPort) : null;
    if (!wireless.host.trim() || !Number.isInteger(port) || port <= 0) {
      return;
    }
    if (wireless.pairing && (!pairingPort || pairingPort <= 0 || !wireless.code.trim())) {
      return;
    }
    setWirelessBusy(true);
    try {
      await invoke('device.connectWireless', {
        host: wireless.host.trim(),
        port,
        pairingPort,
        pairingCode: wireless.pairing ? wireless.code.trim() : null
      });
      setWirelessOpen(false);
    } finally {
      setWirelessBusy(false);
    }
  };

  const enableTcpip = async () => {
    const port = Number(tcpip.port);
    if (!tcpip.host.trim() || !Number.isInteger(port) || port <= 0) {
      return;
    }
    setTcpipBusy(true);
    try {
      await invoke('device.enableTcpip', { host: tcpip.host.trim(), port });
      setTcpipOpen(false);
    } finally {
      setTcpipBusy(false);
    }
  };

  useEffect(() => {
    if (!lanOpen) return;
    const candidate = state.lanCandidates.find((item) => item.canPair);
    if (candidate && !wirelessOpen) {
      // Keep the list visible; pairing is an explicit action.
    }
  }, [lanOpen, state.lanCandidates, wirelessOpen]);

  const selectedResolution = useMemo(
    () => (selected?.screenWidth && selected.screenHeight ? `${selected.screenWidth} × ${selected.screenHeight}` : '未知'),
    [selected]
  );

  return (
    <>
      <div className="page-inner">
        <div className="two-column">
          <section className="panel flush">
            <div className="panel-head" style={{ padding: '24px 24px 0', marginBottom: 16 }}>
              <div>
                <div className="panel-title">已连接设备</div>
                <div className="panel-hint">{state.devices.length} 台设备 · 每 4 秒自动刷新</div>
              </div>
              <Button
                size="small"
                icon={<IconRefresh />}
                onClick={() => invoke('device.refresh')}
                aria-label="刷新设备"
              />
            </div>
            <div style={{ padding: '0 16px 16px' }}>
              {state.devices.length === 0 ? (
                <div className="empty-block">
                  <IconMobile />
                  <div style={{ fontWeight: 600, color: 'var(--color-text-2)' }}>没有检测到设备</div>
                  <div className="empty-hint" style={{ maxWidth: 270 }}>
                    连接 USB 并开启 USB 调试，或使用局域网无线调试。
                  </div>
                </div>
              ) : (
                <div className="device-list">
                  {state.devices.map((device) => (
                    <div
                      key={device.serial}
                      className={`device-row ${device.serial === state.selectedDeviceSerial ? 'active' : ''}`}
                      onClick={() => invoke('device.select', { serial: device.serial })}
                    >
                      <div className="device-icon">
                        {device.connectionKind === 'Emulator' ? <IconDesktop /> : <IconMobile />}
                      </div>
                      <div style={{ minWidth: 0 }}>
                        <div className="device-name">{device.displayName}</div>
                        <div className="device-meta">
                          <Tag size="small" color={device.isOnline ? 'green' : device.state === 'Unauthorized' ? 'orange' : 'red'}>
                            {device.stateText}
                          </Tag>
                          <span>{device.connectionText}</span>
                          <span>·</span>
                          <span>Android {device.androidVersion || '未知'}</span>
                        </div>
                      </div>
                      <div className="device-resolution">{device.screenText}</div>
                    </div>
                  ))}
                </div>
              )}
            </div>
          </section>

          <section className="panel">
            {selected ? (
              <>
                <div className="panel-head">
                  <div style={{ display: 'flex', alignItems: 'center', gap: 16 }}>
                  <div className="device-icon">
                      {selected.connectionKind === 'Emulator' ? <IconDesktop /> : <IconMobile />}
                    </div>
                    <div>
                      <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                        <div className="panel-title">{selected.displayName}</div>
                        <Tag size="small" color={selected.isOnline ? 'green' : 'orange'}>
                          {selected.isOnline ? '在线' : selected.stateText}
                        </Tag>
                      </div>
                      <div className="mono muted" style={{ marginTop: 8 }}>{selected.serial}</div>
                    </div>
                  </div>
                  <Tooltip content="打开 ADB 设置">
                    <Button
                      type="text"
                      shape="circle"
                      icon={<IconSettings />}
                      onClick={() => setPage('settings')}
                      aria-label="打开 ADB 设置"
                    />
                  </Tooltip>
                </div>

                <div className="detail-grid">
                  <div>
                    <div className="detail-label">制造商</div>
                    <div className="detail-value">{selected.manufacturer || '未知'}</div>
                  </div>
                  <div>
                    <div className="detail-label">Android</div>
                    <div className="detail-value">{selected.androidVersion || '未知'} {selected.sdk ? `(API ${selected.sdk})` : ''}</div>
                  </div>
                  <div>
                    <div className="detail-label">当前分辨率</div>
                    <div className="detail-value">{selectedResolution}</div>
                  </div>
                  <div>
                    <div className="detail-label">连接方式</div>
                    <div className="detail-value">{selected.connectionText}</div>
                  </div>
                </div>

                <Divider style={{ margin: '16px 0' }} />

                <Space wrap size={8}>
                  <Button type="primary" icon={<IconWifi />} onClick={() => openWireless()}>
                    连接无线设备
                  </Button>
                  <Button icon={<IconLink />} onClick={() => setTcpipOpen(true)}>
                    启用无线 ADB
                  </Button>
                  <Button icon={<IconRefresh />} onClick={() => invoke('device.reconnect', { serial: selected.serial })}>
                    重新连接
                  </Button>
                  <Button status="danger" onClick={requestDisconnect}>
                    断开
                  </Button>
                </Space>

                <div style={{ marginTop: 16 }}>
                  <div className="panel-title" style={{ marginBottom: 8 }}>ADB 工具链</div>
                  <div className="panel" style={{ padding: 16, background: 'var(--color-fill-1)' }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between', gap: 16, alignItems: 'flex-start' }}>
                      <div style={{ minWidth: 0, flex: '1 1 auto' }}>
                        <div className="mono" style={{ wordBreak: 'break-all', overflowWrap: 'anywhere' }}>{state.adbPath || '未找到 adb.exe'}</div>
                        <div className="meta-text" style={{ marginTop: 8 }}>{state.adbSource}</div>
                      </div>
                      <Tag color="green" style={{ flexShrink: 0 }}>{state.adbVersion || 'ADB 未就绪'}</Tag>
                    </div>
                  </div>
                </div>
              </>
            ) : (
              <div className="empty-block" style={{ minHeight: 300 }}>
                <IconDesktop />
                <div style={{ fontWeight: 600, color: 'var(--color-text-2)' }}>选择一台设备查看详情</div>
                <div className="empty-hint">
                  支持 USB、模拟器与无线 ADB。
                </div>
              </div>
            )}
          </section>
        </div>

        <section className="three-column">
          <div className="panel action-card">
            <div className="action-card-title"><IconLink />USB 调试</div>
            <div className="action-card-actions">
              <Button size="small" icon={<IconRefresh />} onClick={() => invoke('device.refresh')}>
                刷新设备
              </Button>
            </div>
          </div>
          <div className="panel action-card">
            <div className="action-card-title"><IconWifi />无线调试</div>
            <div className="action-card-actions">
              <Button size="small" icon={<IconScan />} onClick={openLan}>
                扫描局域网
              </Button>
            </div>
          </div>
          <div className="panel action-card">
            <div className="action-card-title"><IconSettings />连接诊断</div>
            <div className="action-card-actions">
              <Button size="small" icon={<IconRefresh />} onClick={() => invoke('adb.restart')}>
                重启 ADB
              </Button>
              <Button size="small" icon={<IconCheckCircle />} onClick={() => invoke('adb.test')}>
                检测
              </Button>
            </div>
          </div>
        </section>
      </div>

      <Modal
        title="连接无线设备"
        visible={wirelessOpen}
        onCancel={() => setWirelessOpen(false)}
        onOk={connectWireless}
        okText="连接"
        cancelText="取消"
        confirmLoading={wirelessBusy}
        autoFocus={false}
      >
        <Form layout="vertical" style={{ marginTop: 8 }}>
          <div className="form-grid">
            <Form.Item label="设备 IP / 主机名" required>
              <Input
                value={wireless.host}
                onChange={(value) => setWireless((current) => ({ ...current, host: value }))}
                placeholder="例如 192.168.1.23"
              />
            </Form.Item>
            <Form.Item label="调试端口" required>
              <Input
                value={wireless.port}
                onChange={(value) => setWireless((current) => ({ ...current, port: value }))}
                placeholder="5555"
              />
            </Form.Item>
          </div>
          <div className="form-row">
            <div className="form-row-copy">
              <div className="form-row-title">首次配对</div>
              <div className="form-row-desc">Android 11+ 首次连接需要手机无线调试页面显示的 6 位配对码。</div>
            </div>
            <Switch
              checked={wireless.pairing}
              onChange={(checked) => setWireless((current) => ({ ...current, pairing: checked }))}
            />
          </div>
          {wireless.pairing && (
            <div className="form-grid" style={{ marginTop: 16 }}>
              <Form.Item label="配对端口" required>
                <Input
                  value={wireless.pairingPort}
                  onChange={(value) => setWireless((current) => ({ ...current, pairingPort: value }))}
                  placeholder="例如 34235"
                />
              </Form.Item>
              <Form.Item label="6 位配对码" required>
                <Input.Password
                  value={wireless.code}
                  onChange={(value) => setWireless((current) => ({ ...current, code: value }))}
                  placeholder="手机屏幕上显示"
                />
              </Form.Item>
            </div>
          )}
          <div className="meta-text">
            配对码只用于本次连接，不会写入配置或日志。
          </div>
        </Form>
      </Modal>

      <Modal
        title="启用无线 ADB（tcpip）"
        visible={tcpipOpen}
        onCancel={() => setTcpipOpen(false)}
        onOk={enableTcpip}
        okText="启用并连接"
        cancelText="取消"
        confirmLoading={tcpipBusy}
        autoFocus={false}
      >
        <div className="panel-hint" style={{ marginBottom: 16 }}>
          将当前 USB 设备切换到 TCP/IP 模式。设备需先通过 USB 连接并授权。
        </div>
        <Form layout="vertical">
          <div className="form-grid">
            <Form.Item label="设备 IP" required>
              <Input
                value={tcpip.host}
                onChange={(value) => setTcpip((current) => ({ ...current, host: value }))}
                placeholder="例如 192.168.1.23"
              />
            </Form.Item>
            <Form.Item label="端口" required>
              <Input
                value={tcpip.port}
                onChange={(value) => setTcpip((current) => ({ ...current, port: value }))}
                placeholder="5555"
              />
            </Form.Item>
          </div>
        </Form>
      </Modal>

      <Modal
        title="发现局域网设备"
        visible={lanOpen}
        onCancel={() => setLanOpen(false)}
        footer={
          <Space>
            <Button onClick={() => setLanOpen(false)}>关闭</Button>
            <Button type="primary" icon={<IconScan />} loading={lanBusy} onClick={async () => {
              setLanBusy(true);
              try {
                await invoke('device.scanLan');
              } finally {
                setLanBusy(false);
              }
            }}>
              重新扫描
            </Button>
          </Space>
        }
        style={{ width: 680 }}
      >
        <div className="panel-hint" style={{ marginBottom: 16 }}>{state.lanScanStatus}</div>
        {state.lanCandidates.length === 0 ? (
          <div className="empty-block" style={{ minHeight: 220 }}>
            <IconScan />
            <div>未发现无线调试设备</div>
            <div className="empty-hint">
              请确认手机与电脑在同一 Wi-Fi，并保持无线调试页面打开。
            </div>
          </div>
        ) : (
          <div className="device-list">
            {state.lanCandidates.map((candidate) => (
              <div className="device-row" key={candidate.instanceName} style={{ cursor: 'default' }}>
                <div className="device-icon"><IconWifi /></div>
                <div style={{ minWidth: 0 }}>
                  <div className="device-name">{candidate.displayName}</div>
                  <div className="device-meta">
                    <span className="mono">{candidate.endpoint}</span>
                    <span>·</span>
                    <span>{candidate.pairingText}</span>
                  </div>
                  <div className="mono muted" style={{ marginTop: 8 }}>
                    {candidate.instanceName}
                  </div>
                </div>
                <Space size={8}>
                  <Button
                    size="small"
                    type="primary"
                    disabled={!candidate.canConnect}
                    onClick={() => {
                      setLanOpen(false);
                      openWireless(candidate);
                    }}
                  >
                    连接
                  </Button>
                  <Button
                    size="small"
                    disabled={!candidate.canPair}
                    onClick={() => {
                      setLanOpen(false);
                      openWireless(candidate);
                    }}
                  >
                    配对
                  </Button>
                </Space>
              </div>
            ))}
          </div>
        )}
      </Modal>

      <Modal
        title={selected?.connectionKind === 'Usb' ? 'USB 连接' : '断开设备连接'}
        visible={disconnectOpen}
        onOk={() => disconnectDevice(true)}
        onCancel={() => {
          if (!disconnectBusy) setDisconnectOpen(false);
        }}
        okText="重启 ADB"
        cancelText="取消"
        confirmLoading={disconnectBusy}
        autoFocus={false}
      >
        <div style={{ lineHeight: 1.8 }}>
          {selected?.connectionKind === 'Usb'
            ? 'USB 设备无法由软件逻辑断开，请直接拔下数据线。'
            : '当前设备连接由 ADB 管理，无法单独断开。'}
        </div>
        <div style={{ lineHeight: 1.8, marginTop: 8 }}>
          是否改为重启 ADB 服务（会断开所有设备并重新枚举）？
        </div>
      </Modal>
    </>
  );
}
