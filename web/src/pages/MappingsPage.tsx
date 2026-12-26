import { useMemo, useState } from 'react';
import {
  Button,
  Dropdown,
  Input,
  Menu,
  Modal,
  Select,
  Space,
  Switch,
  Table,
  Tag
} from '@arco-design/web-react';
import type { TableColumnProps } from '@arco-design/web-react';
import {
  IconCamera,
  IconCommand,
  IconDelete,
  IconDownload,
  IconEdit,
  IconMore,
  IconPlus,
  IconUpload
} from '@arco-design/web-react/icon';
import type { AppState, MappingDto, ProfileDto } from '../api/types';
import { run } from '../utils/run';

interface Props {
  state: AppState;
  setPage: (page: string) => void;
}

export default function MappingsPage({ state, setPage }: Props) {
  const [renameOpen, setRenameOpen] = useState(false);
  const [renameValue, setRenameValue] = useState('');
  const active = state.profiles.find((profile) => profile.id === state.activeProfileId) ?? null;

  const profileOptions = useMemo(
    () => state.profiles.map((profile) => ({ label: profile.name, value: profile.id })),
    [state.profiles]
  );

  const confirmDeleteMapping = (mapping: MappingDto) => {
    Modal.confirm({
      title: '删除映射',
      content: `确定删除“${mapping.name}”（${mapping.keyDisplay}）吗？`,
      okText: '删除',
      cancelText: '取消',
      okButtonProps: { status: 'danger' },
      onOk: async () => {
        await run('mapping.delete', { id: mapping.id });
      }
    });
  };

  const confirmDeleteProfile = () => {
    if (!active) return;
    Modal.confirm({
      title: '删除方案',
      content: `确定删除方案“${active.name}”及其中 ${active.mappings.length} 条映射吗？`,
      okText: '删除',
      cancelText: '取消',
      okButtonProps: { status: 'danger' },
      onOk: async () => {
        await run('profiles.delete');
      }
    });
  };

  const rename = async () => {
    if (!renameValue.trim()) return;
    const ok = await run<boolean>('profiles.rename', { name: renameValue.trim() });
    if (ok !== false) {
      setRenameOpen(false);
    }
  };

  const columns: TableColumnProps<MappingDto>[] = [
    {
      title: '启用',
      width: 64,
      render: (_, record) => (
        <Switch
          size="small"
          checked={record.enabled}
          onChange={(checked) => run('mapping.setEnabled', { id: record.id, enabled: checked })}
        />
      )
    },
    {
      title: '名称',
      dataIndex: 'name',
      render: (value: string, record) => (
        <div>
          <div style={{ fontWeight: 550 }}>{value}</div>
          <div className="meta-text" style={{ marginTop: 8 }}>{record.id.slice(0, 8)}</div>
        </div>
      )
    },
    {
      title: '按键',
      width: 110,
      render: (_, record) => <Tag color="arcoblue">{record.keyDisplay}</Tag>
    },
    {
      title: '坐标',
      width: 130,
      render: (_, record) => <span className="mono">({record.x}, {record.y})</span>
    },
    {
      title: '次数 / 间隔',
      width: 120,
      render: (_, record) => <span className="mono">{record.count} 次 · {record.intervalMs} ms</span>
    },
    {
      title: '操作',
      width: 110,
      align: 'right',
      render: (_, record) => (
        <Space size={8}>
          <Button
            type="text"
            size="small"
            icon={<IconEdit />}
            onClick={async () => {
              await run('mapping.beginEdit', { id: record.id });
              setPage('editor');
            }}
          />
          <Button
            type="text"
            size="small"
            status="danger"
            icon={<IconDelete />}
            onClick={() => confirmDeleteMapping(record)}
          />
        </Space>
      )
    }
  ];

  return (
    <>
      <div className="page-inner">
        <div className="stat-strip">
          <div className="stat-cell">
            <div className="stat-label">当前方案</div>
            <div className="stat-value small">{active?.name ?? '无方案'}</div>
          </div>
          <div className="stat-cell">
            <div className="stat-label">映射数量</div>
            <div className="stat-value">{active?.mappings.length ?? 0}</div>
          </div>
          <div className="stat-cell">
            <div className="stat-label">已启用</div>
            <div className="stat-value">{active?.enabledCount ?? 0}</div>
          </div>
          <div className="stat-cell">
            <div className="stat-label">校准分辨率</div>
            <div className="stat-value small">{active?.referenceText ?? '未校准'}</div>
          </div>
        </div>

        <section className="panel">
          <div className="panel-head">
            <div style={{ display: 'flex', alignItems: 'center', gap: 8, minWidth: 0 }}>
              <Select
                value={state.activeProfileId ?? undefined}
                options={profileOptions}
                onChange={(value) => run('profiles.select', { id: value })}
                style={{ width: 220 }}
                placeholder="选择方案"
              />
              <Tag color="gray">{active?.summary ?? '暂无映射'}</Tag>
            </div>
            <Space size={8}>
              <Button
                type="primary"
                icon={<IconPlus />}
                onClick={async () => {
                  await run('mapping.beginAdd');
                  setPage('editor');
                }}
              >
                新建映射
              </Button>
              <Dropdown
                droplist={
                  <Menu
                    onClickMenuItem={(key) => {
                      if (key === 'rename') {
                        setRenameValue(active?.name ?? '');
                        setRenameOpen(true);
                      } else if (key === 'duplicate') {
                        run('profiles.duplicate');
                      } else if (key === 'delete') {
                        confirmDeleteProfile();
                      } else if (key === 'import') {
                        run('profiles.import');
                      } else if (key === 'export') {
                        run('profiles.export');
                      }
                    }}
                  >
                    <Menu.Item key="rename">重命名方案</Menu.Item>
                    <Menu.Item key="duplicate">复制方案</Menu.Item>
                    <Menu.Item key="import">导入方案…</Menu.Item>
                    <Menu.Item key="export">导出方案…</Menu.Item>
                    <Menu.Item key="delete">删除方案</Menu.Item>
                  </Menu>
                }
                trigger="click"
              >
                <Button icon={<IconMore />}>方案</Button>
              </Dropdown>
              <Button icon={<IconPlus />} onClick={() => run('profiles.add')}>新建方案</Button>
            </Space>
          </div>

          {active && active.mappings.length > 0 ? (
            <Table
              rowKey="id"
              columns={columns}
              data={active.mappings}
              pagination={false}
              border={false}
              size="small"
              hover
              noDataElement="暂无映射"
            />
          ) : (
            <div className="empty-block">
              <IconEdit />
              <div style={{ color: 'var(--color-text-2)', fontWeight: 600 }}>还没有映射</div>
              <Button
                type="primary"
                icon={<IconPlus />}
                onClick={async () => {
                  await run('mapping.beginAdd');
                  setPage('editor');
                }}
              >
                新建映射
              </Button>
            </div>
          )}
        </section>

        <div className="three-column">
          <div className="panel action-card">
            <div className="action-card-title"><IconCamera />截图取点</div>
            <div className="action-card-actions">
              <Button size="small" icon={<IconEdit />} onClick={() => setPage('editor')}>
                打开坐标编辑
              </Button>
            </div>
          </div>
          <div className="panel action-card">
            <div className="action-card-title"><IconCommand />按键捕获</div>
            <div className="action-card-actions">
              <Button
                size="small"
                icon={<IconPlus />}
                onClick={async () => {
                  await run('mapping.beginAdd');
                  setPage('editor');
                }}
              >
                新建映射
              </Button>
            </div>
          </div>
          <div className="panel action-card">
            <div className="action-card-title"><IconUpload />配置迁移</div>
            <div className="action-card-actions">
              <Button size="small" icon={<IconUpload />} onClick={() => run('profiles.import')}>导入</Button>
              <Button size="small" icon={<IconDownload />} onClick={() => run('profiles.export')}>导出</Button>
            </div>
          </div>
        </div>
      </div>

      <Modal
        title="重命名方案"
        visible={renameOpen}
        onCancel={() => setRenameOpen(false)}
        onOk={rename}
        okText="保存"
        cancelText="取消"
        autoFocus={false}
      >
        <Input
          value={renameValue}
          onChange={setRenameValue}
          onPressEnter={rename}
          placeholder="方案名称"
          maxLength={40}
        />
      </Modal>
    </>
  );
}
