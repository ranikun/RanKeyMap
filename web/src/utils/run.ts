import { Message } from '@arco-design/web-react';
import { invoke } from '../api/bridge';

export async function run<T = unknown>(command: string, payload?: unknown, timeoutMs?: number): Promise<T | undefined> {
  try {
    return await invoke<T>(command, payload, timeoutMs);
  } catch (error) {
    Message.error(error instanceof Error ? error.message : String(error));
    return undefined;
  }
}
