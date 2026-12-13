# Arco Design 使用规范（RanKeyMap）

> 项目实际版本：`@arco-design/web-react@2.66.19`、React `18.3.1`、Vite `6.0.7`。
> 官方文档：<https://arco.design/react/docs/start>；React 组件：<https://arco.design/react/components/button>。
> 本目录 `docs/arco/` 保存了开发时使用的官方文档快照，API 以安装版本的类型定义和快照为准。

## 强制规则

1. 只使用 `@arco-design/web-react`，禁止混用 Ant Design、Element Plus、MUI 等组件库。
2. 不自行发明组件、属性或事件；先查 `node_modules/@arco-design/web-react/es/**/interface.d.ts` 或官方文档。
3. 原生 HTML 只用于布局容器和图片/画布；输入、按钮、选择、开关、表格、弹窗必须用 Arco。
4. 不自造基础主题；通过 Arco CSS 变量和 `body[arco-theme]` 切换亮暗，少量布局 CSS 不覆盖组件内部结构。
5. 生产样式必须从入口显式引入一次：
   ```ts
   import '@arco-design/web-react/dist/css/arco.css';
   ```
   不要依赖开发态注入的样式。
6. 不无理由升级 React、Arco、Vite；升级必须更新本文件和 `docs/UI_MIGRATION.md`。

## 已确认 API 差异

- Modal/Drawer 使用 `visible`，不是 Ant Design 的 `open`。
- 表单/输入使用 `onChange(value)`；Select 使用 `onChange(value)`，Dropdown 菜单使用 `Menu onClickMenuItem(key)`。
- Modal 确认使用 `Modal.confirm({ title, content, onOk, okText, cancelText })`；页面内弹窗使用 `<Modal visible onCancel onOk>`。
- `ConfigProvider` 提供 locale；暗色通过 `document.body.setAttribute('arco-theme', 'dark')`，不是 `ConfigProvider` 的 `theme` 布尔值。
- 组件样式按需 tree-shaking 是 JS 层面；本项目为桌面发布包，直接引入完整 `arco.css`，确保生产环境无样式丢失。
- 图标从 `@arco-design/web-react/icon` 具名导入；不存在的图标会在 TypeScript 构建时失败（例如 `IconUsb` 不存在，使用 `IconLink`/`IconMobile`）。
- `Tag` 的颜色使用 Arco 预设色名（`arcoblue`、`green`、`orange`、`red`、`gray`）或合法 CSS 色值。
- `Table` 使用 `columns` + `data` + `rowKey`；不传入 Ant Design 的 `dataSource`。
- 不使用 `Form.create`（旧版 API）；使用受控值 + `Form.Item`，业务校验仍由 .NET 端完成。

## 组件与页面映射

| 页面 | Arco 组件 |
|---|---|
| 外壳 | `Layout`、`Menu`、`Button`、`Tag`、`Tooltip`、`Message`、`Spin` |
| 设备 | `Button`、`Tag`、`Modal`、`Form`、`Input`、`Switch`、`Space` |
| 映射 | `Table`、`Select`、`Switch`、`Dropdown`、`Menu`、`Modal`、`Input` |
| 坐标编辑 | `Form`、`Input`、`Switch`、`Button`、`Alert`、`Divider` |
| 运行 | `Button`、`Tag`、`Space`、`Tooltip` |
| 设置 | `Form`、`Input`、`Switch`、`Radio`、`Button`、`Alert`、`Divider` |

## 主题

- 默认暗色：`main.tsx` 在 body 设置 `arco-theme=dark`。
- 设置页 `Radio.Group` 切换深/浅色，写入 `localStorage['rankeymap.theme']`。
- 布局色使用 `var(--color-bg-1/2/3)`、`var(--color-fill-1/2)`、`var(--color-text-1/2/3)`、`var(--primary-6)`（RGB 三元组，需 `rgb(var(--primary-6))`）。
- 不硬编码大面积背景色；渐变/阴影只用于外壳。

## 参考

- [快速上手](https://arco.design/react/docs/start)
- [定制主题](https://arco.design/react/docs/theme)
- [Button](https://arco.design/react/components/button)
- [Modal](https://arco.design/react/components/modal)
- [Form](https://arco.design/react/components/form)
- [Table](https://arco.design/react/components/table)
- [Arco Pro](https://github.com/arco-design/arco-design-pro)
