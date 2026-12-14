import { type APIRequestContext, expect } from '@playwright/test';
import { RATE_LIMIT_RETRY, RATE_LIMIT_WAIT } from '@pages/LoginPage';

export type ContractType = 'Services' | 'Supply' | 'License' | 'Lease' | 'NDA';
export type RenewalType = 'None' | 'Manual' | 'Auto';

export type ContractInput = {
  title: string;
  description?: string;
  counterpartyName: string;
  contractType: ContractType;
  value: number;
  startDate: string;
  endDate: string;
  renewalType: RenewalType;
  renewalNoticeDays?: number;
};

export type Contract = { id: string; referenceNumber: string; status: string };

/** One entry of a contract's history (GET /api/v1/contracts/{id}/audit), oldest first. */
export type AuditEntry = {
  id: number;
  timestamp: string;
  actorUserId: string | null;
  actorDisplayName: string;
  action: string;
  /** JSON text, as stored (AU-02). */
  changes: string | null;
  correlationId: string;
};

export type Page<T> = { items: T[]; totalCount: number; page: number; pageSize: number; totalPages: number };

/**
 * Arranges contract data through the REST API (spec §9.2), signed in as one user.
 * UI tests use it to get a contract into the state they need without driving every form;
 * the UI itself is what they assert on.
 */
export class ContractsApi {
  private constructor(
    private readonly request: APIRequestContext,
    private readonly token: string,
  ) {}

  /**
   * Tokens already issued in this worker, by user. Sign-in is rate limited per IP (AUTH-06), and
   * tests run in parallel from one machine, so each worker signs each user in once and reuses the
   * token until it's close to expiring, rather than signing in for every test.
   */
  private static readonly tokens = new Map<string, { token: string; expiresAt: number }>();

  static async signIn(request: APIRequestContext, userName: string, password: string): Promise<ContractsApi> {
    const cached = ContractsApi.tokens.get(userName);
    if (cached && cached.expiresAt - Date.now() > 5 * 60_000) {
      return new ContractsApi(request, cached.token);
    }

    // Rate limited per IP (AUTH-06): on 429, wait and retry within the limit's one-minute window.
    const deadline = Date.now() + RATE_LIMIT_WAIT;
    let response = await request.post('/api/v1/auth/token', { data: { userName, password } });
    while (response.status() === 429 && Date.now() < deadline) {
      await new Promise((resolve) => setTimeout(resolve, RATE_LIMIT_RETRY));
      response = await request.post('/api/v1/auth/token', { data: { userName, password } });
    }
    await expect(response, `sign in to the API as ${userName}`).toBeOK();
    const { accessToken, expiresAt } = (await response.json()) as { accessToken: string; expiresAt: string };
    ContractsApi.tokens.set(userName, { token: accessToken, expiresAt: Date.parse(expiresAt) });
    return new ContractsApi(request, accessToken);
  }

  private get headers() {
    return { Authorization: `Bearer ${this.token}` };
  }

  async create(input: ContractInput): Promise<Contract> {
    const response = await this.request.post('/api/v1/contracts', { headers: this.headers, data: input });
    await expect(response, 'POST /api/v1/contracts').toBeOK();
    return (await response.json()) as Contract;
  }

  async submit(contract: Contract): Promise<Contract> {
    return this.transition(contract, 'submit');
  }

  async forward(contract: Contract): Promise<Contract> {
    return this.transition(contract, 'forward');
  }

  async approve(contract: Contract): Promise<Contract> {
    return this.transition(contract, 'approve');
  }

  async returnForChanges(contract: Contract, comment: string): Promise<Contract> {
    return this.transition(contract, 'return', { comment });
  }

  async reject(contract: Contract, comment: string): Promise<Contract> {
    return this.transition(contract, 'reject', { comment });
  }

  async terminate(contract: Contract, reason: string): Promise<Contract> {
    return this.transition(contract, 'terminate', { reason });
  }

  /** Replaces a draft's details (PUT, with the If-Match its GET returns, CT-05). */
  async update(contract: Contract, input: ContractInput): Promise<Contract> {
    const current = await this.request.get(`/api/v1/contracts/${contract.id}`, { headers: this.headers });
    await expect(current, `GET ${contract.referenceNumber}`).toBeOK();
    const response = await this.request.put(`/api/v1/contracts/${contract.id}`, {
      headers: { ...this.headers, 'If-Match': current.headers()['etag'] },
      data: input,
    });
    await expect(response, `PUT ${contract.referenceNumber}`).toBeOK();
    return (await response.json()) as Contract;
  }

  async delete(contract: Contract): Promise<void> {
    const response = await this.request.delete(`/api/v1/contracts/${contract.id}`, { headers: this.headers });
    await expect(response, `DELETE ${contract.referenceNumber}`).toBeOK();
  }

  /** The contract's history, oldest first. */
  async history(contract: Contract): Promise<AuditEntry[]> {
    const response = await this.send('GET', `/api/v1/contracts/${contract.id}/audit`);
    await expect(response, `GET history of ${contract.referenceNumber}`).toBeOK();
    return ((await response.json()) as Page<AuditEntry>).items;
  }

  /** Any request as this user, for tests that check the status code. */
  async send(method: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE', path: string, data?: object) {
    return this.request.fetch(path, { method, headers: this.headers, data });
  }

  /** Creates a contract and takes it to Active (or Approved, if it starts later): submit as this user, forward and approve as the others. */
  async createActive(input: ContractInput, reviewer: ContractsApi, approver: ContractsApi): Promise<Contract> {
    let contract = await this.create(input);
    contract = await this.submit(contract);
    contract = await reviewer.forward(contract);
    return approver.approve(contract);
  }

  private async transition(contract: Contract, action: string, body: object = {}): Promise<Contract> {
    const response = await this.request.post(`/api/v1/contracts/${contract.id}/${action}`, { headers: this.headers, data: body });
    await expect(response, `POST ${action} ${contract.referenceNumber}`).toBeOK();
    return (await response.json()) as Contract;
  }
}
