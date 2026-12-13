import React from 'react';
import ReactDOM from 'react-dom/client';
import { ConfigProvider, Message } from '@arco-design/web-react';
import zhCN from '@arco-design/web-react/es/locale/zh-CN';
import '@arco-design/web-react/dist/css/arco.css';
import './styles/global.css';
import App from './App';

Message.config({ maxCount: 3 });

const savedTheme = localStorage.getItem('rankeymap.theme');
document.body.setAttribute('arco-theme', savedTheme === 'light' ? 'light' : 'dark');

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <ConfigProvider locale={zhCN}>
      <App />
    </ConfigProvider>
  </React.StrictMode>
);
