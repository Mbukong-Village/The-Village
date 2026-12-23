import type { Child, ChildRequest, Dashboard, FamilyGroups } from './types'

// Everything the web app needs from the family API (Parents only). Methods reject with ApiError:
// 400 with field errors, 403 for non-Parents, 404 child_not_found, 409 child_limit_reached.
export interface FamilyApi {
  listChildren(): Promise<Child[]>
  getChild(id: string): Promise<Child>
  addChild(req: ChildRequest): Promise<Child>
  updateChild(id: string, req: ChildRequest): Promise<Child>
  removeChild(id: string): Promise<void>
  /** Creates the family on first call. */
  getDashboard(): Promise<Dashboard>
  getGroups(): Promise<FamilyGroups>
}
