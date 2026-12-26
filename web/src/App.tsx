import { useEffect, useMemo, useRef, useState } from 'react';
import { Button, Layout, Menu, Message, Spin, Tag, Tooltip } from '@arco-design/web-react';
import {
  IconClose,
  IconDesktop,
  IconEdit,
  IconList,
  IconMoon,
  IconPlayCircle,
  IconSettings,
  IconSun
} from '@arco-design/web-react/icon';
import { attachBridge, invoke, subscribeState } from './api/bridge';
import type { AppState, ToastKind } from './api/types';
import DevicePage from './pages/DevicePage';
import MappingsPage from './pages/MappingsPage';
import EditorPage from './pages/EditorPage';
import RunPage from './pages/RunPage';
import SettingsPage from './pages/SettingsPage';
import brandIcon from './assets/brand-elf.png';
import './styles/global.css';

const { Sider, Header, Content } = Layout;

type PageKey = 'device' | 'mappings' | 'editor' | 'run' | 'settings';

const pageMeta: Record<PageKey, string> = {
  device: '设备管理',
  mappings: '映射管理',
  editor: '坐标编辑',
  run: '运行与日志',
  settings: '设置'
};

const navItems = [
  { key: 'device', icon: <IconDesktop />, label: '设备管理' },
  { key: 'mappings', icon: <IconList />, label: '映射管理' },
  { key: 'editor', icon: <IconEdit />, label: '坐标编辑' },
  { key: 'run', icon: <IconPlayCircle />, label: '运行与日志' },
  { key: 'settings', icon: <IconSettings />, label: '设置' }
];

type ThemeMode = 'system' | 'dark' | 'light';
type EffectiveTheme = 'dark' | 'light';
const systemThemeQuery = '(prefers-color-scheme: dark)';

function readThemeMode(): ThemeMode {
  const saved = localStorage.getItem('rankeymap.themeMode');
  return saved === 'dark' || saved === 'light' || saved === 'system' ? saved : 'system';
}

export default function App() {
  const [state, setState] = useState<AppState | null>(null);
  const [error, setError] = useState('');
  const [page, setPage] = useState<PageKey>(() => {
    const saved = localStorage.getItem('rankeymap.page');
    return (saved as PageKey) || 'device';
  });
  const [themeMode, setThemeMode] = useState<ThemeMode>(readThemeMode);
  const [systemTheme, setSystemTheme] = useState<EffectiveTheme>(() =>
    window.matchMedia(systemThemeQuery).matches ? 'dark' : 'light'
  );
  const theme: EffectiveTheme = themeMode === 'system' ? systemTheme : themeMode;
  const lastToast = useRef(0);
  const lastPageSync = useRef('');

  useEffect(() => {
    const media = window.matchMedia(systemThemeQuery);
    const sync = () => setSystemTheme(media.matches ? 'dark' : 'light');
    sync();
    media.addEventListener('change', sync);
    return () => media.removeEventListener('change', sync);
  }, []);

  useEffect(() => {
    const detach = attachBridge();
    const unsubscribe = subscribeState(setState);
    invoke<AppState>('app.getState')
      .then(setState)
      .catch((reason) => setError(reason instanceof Error ? reason.message : String(reason)));

    return () => {
      unsubscribe();
      detach();
    };
  }, []);

  useEffect(() => {
    if (page === 'editor' && state) {
      invoke('mapping.ensureEditor').catch(() => undefined);
    }
  }, [page, Boolean(state)]);

  useEffect(() => {
    document.body.setAttribute('arco-theme', theme);
    localStorage.setItem('rankeymap.themeMode', themeMode);
    localStorage.setItem('rankeymap.theme', theme);
    invoke('app.setTheme', { theme }).catch(() => undefined);
  }, [theme, themeMode]);

  useEffect(() => {
    localStorage.setItem('rankeymap.page', page);
  }, [page]);

  useEffect(() => {
    if (!state) return;
    if (state.toastSequence > 0 && state.toastSequence !== lastToast.current) {
      lastToast.current = state.toastSequence;
      showToast(state.toastKind, state.toastMessage);
    }
  }, [state?.toastSequence]);

  useEffect(() => {
    if (!state) return;
    const expected = state.currentPage as PageKey;
    if (expected && pageMeta[expected] && lastPageSync.current !== expected) {
      lastPageSync.current = expected;
      if (expected === 'editor' || (expected === 'mappings' && page === 'editor')) {
        setPage(expected);
      }
    }
  }, [state?.currentPage]);

  const navigate = (next: string) => {
    if (next === 'editor') {
      invoke('mapping.ensureEditor').catch(() => undefined);
    }
    setPage(next as PageKey);
  };
  const title = pageMeta[page];
  const selectedDevice = state?.devices.find((device) => device.serial === state.selectedDeviceSerial);

  const content = useMemo(() => {
    if (!state) return null;
    switch (page) {
      case 'device':
        return <DevicePage state={state} setPage={navigate} />;
      case 'mappings':
        return <MappingsPage state={state} setPage={navigate} />;
      case 'editor':
        return <EditorPage state={state} setPage={navigate} />;
      case 'run':
        return <RunPage state={state} setPage={navigate} />;
      case 'settings':
        return (
          <SettingsPage
            state={state}
            themeMode={themeMode}
            setThemeMode={setThemeMode}
          />
        );
      default:
        return null;
    }
  }, [state, page, themeMode, systemTheme]);

  if (error) {
    return (
      <div className="boot-screen">
        <div className="boot-card">
          <IconDesktop style={{ fontSize: 30, color: 'rgb(var(--danger-6))' }} />
          <div className="boot-title">界面宿主未就绪</div>
          <div className="boot-desc">{error}</div>
          <Button
            type="primary"
            style={{ marginTop: 16 }}
            onClick={() => {
              setError('');
              invoke<AppState>('app.getState').then(setState).catch((reason) => setError(String(reason)));
            }}
          >
            重试连接
          </Button>
        </div>
      </div>
    );
  }

  if (!state) {
    return (
      <div className="boot-screen">
        <div className="boot-card">
          <Spin size={26} />
          <div className="boot-title">正在加载 RanKeyMap</div>
          <div className="boot-desc">连接 .NET 宿主与 Arco Design 界面…</div>
        </div>
      </div>
    );
  }

  return (
    <Layout className="app-frame">
      <Sider width={248} className="app-sider" theme={theme}>
        <div className="sider-brand">
          <img className="brand-mark" src={brandIcon} alt="RanKeyMap" />
          <div className="brand-name">RanKeyMap</div>
        </div>
        <Menu
          className="nav-menu"
          theme={theme}
          selectedKeys={[page]}
          onClickMenuItem={(key) => setPage(key as PageKey)}
        >
          {navItems.map((item) => (
            <Menu.Item key={item.key}>
              {item.icon}
              {item.label}
            </Menu.Item>
          ))}
        </Menu>
        <div className="sider-footer">
          <div className="sider-status">
            <span>v{state.version}</span>
            <Tag size="small" color={state.adbReady ? 'green' : 'red'}>
              ADB {state.adbReady ? '就绪' : '未就绪'}
            </Tag>
          </div>
          <div className="sider-status">
            <span>{state.isElevated ? '管理员权限' : '标准权限'}</span>
            <span>{state.runStateTitle}</span>
          </div>
        </div>
      </Sider>

      <Layout className="app-main" style={{ background: 'transparent' }}>
        <Header className="app-header">
          <h1 className="page-title">{title}</h1>
          <div className="header-actions">
            <Tag color={state.runState === 'Running' ? 'green' : state.runState === 'Paused' ? 'orange' : 'gray'}>
              {state.runStateTitle}
            </Tag>
            {selectedDevice && (
              <Tag color="gray">{selectedDevice.displayName}</Tag>
            )}
            <Tooltip content={theme === 'dark' ? '切换浅色主题' : '切换深色主题'}>
              <Button
                shape="circle"
                type="text"
                icon={theme === 'dark' ? <IconSun /> : <IconMoon />}
                onClick={() => setThemeMode(theme === 'dark' ? 'light' : 'dark')}
              />
            </Tooltip>
          </div>
        </Header>
        <Content className="page-scroll">
          <div className="fade-in" key={page}>
            {content}
          </div>
        </Content>
      </Layout>

      {state.isBusy && (
        <div className="busy-mask">
          <div className="busy-box">
            <Spin size={20} />
            <span>{state.busyText || '正在处理…'}</span>
          </div>
        </div>
      )}
    </Layout>
  );
}

function showToast(kind: ToastKind, message: string) {
  if (!message) return;

  let dismiss: (() => void) | undefined;
  const close = () => dismiss?.();
  const content = (
    <span className="toast-content">
      <span className="toast-message">{message}</span>
      <Button
        className="toast-close"
        type="text"
        size="mini"
        icon={<IconClose />}
        aria-label="关闭通知"
        onClick={close}
      />
    </span>
  );
  const config = {
    content,
    duration: 5000,
    closable: false,
    showIcon: true,
    className: 'app-toast'
  };

  const handle = (() => {
    switch (kind) {
      case 'Success':
        return Message.success(config);
      case 'Warning':
        return Message.warning(config);
      case 'Error':
        return Message.error(config);
      default:
        return Message.info(config);
    }
  })();

  dismiss = () => handle();
}
