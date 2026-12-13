import { type APIRequestContext, expect } from '@playwright/test';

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

  static async signIn(request: APIRequestContext, userName: string, password: string): Promise<ContractsApi> {
    const response = await request.post('/api/v1/auth/token', { data: { userName, password } });
    await expect(response, `sign in to the API as ${userName}`).toBeOK();
    const { accessToken } = (await response.json()) as { accessToken: string };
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

  private async transition(contract: Contract, action: string): Promise<Contract> {
    const response = await this.request.post(`/api/v1/contracts/${contract.id}/${action}`, { headers: this.headers, data: {} });
    await expect(response, `POST ${action} ${contract.referenceNumber}`).toBeOK();
    return (await response.json()) as Contract;
  }
}
