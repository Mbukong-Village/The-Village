/*
 * The stubs' side of "Account deletion and data export" (SPEC.md): each stub that keeps someone's data
 * registers what export shows of it and what deleting the account does to it, as the API's services do.
 * stubAuthApi.deleteAccount and exportData run every part. No imports, so any stub can register.
 */
export interface StubPersonalDataPart {
  export(userId: string): unknown
  remove(userId: string): void
}

const parts = new Map<string, StubPersonalDataPart>()

export function stubRegisterPersonalData(key: string, part: StubPersonalDataPart) {
  parts.set(key, part)
}

export const stubPersonalDataParts = () => [...parts.entries()]
