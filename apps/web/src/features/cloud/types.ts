export type SiteStatus = 'Active' | 'Revoked'
export type AlertSeverity = 'Info' | 'Warning' | 'Critical'
export type Metrics = Record<string, number>
export interface BackupHealth { lastRunAt: string | null; nextRunAt: string | null; lastError: string | null; offsiteTarget: string | null; encrypted: boolean; lastOffsiteAt: string | null; offsiteError: string | null }
export interface SiteCard {
  id: string; name: string; status: SiteStatus; branchName: string | null; currency: string | null; lastSeenAt: string | null; online: boolean; appVersion: string | null
  metrics: Metrics; now: Metrics; backup: BackupHealth | null; openAlerts: number; estimated: boolean
}
export interface CloudAlert {
  id: string; siteId: string; siteName: string; kind: string; severity: AlertSeverity; message: string; raisedAt: string; lastSeenAt: string; clearedAt: string | null
  acknowledgedAt: string | null; acknowledgedByName: string | null
}
export interface TrendPoint { date: string; siteId: string; sales: number; rooms: number; occupancy: number }
export interface Overview { date: string; sites: SiteCard[]; totals: Metrics; currencies: string[]; alerts: CloudAlert[]; trend: TrendPoint[] }
export interface Breakdown { key: string; label: string; value: number }
export interface SiteDetail { site: SiteCard; from: string; to: string; series: { date: string; metrics: Metrics }[]; breakdownDate: string | null; breakdowns: Breakdown[]; alerts: CloudAlert[]; periodTotals: Metrics }
export interface CloudSite {
  id: string; name: string; status: SiteStatus; keyPrefix: string; createdAt: string; createdByName: string; linkedAt: string | null; lastSeenAt: string | null; lastAddress: string | null
  appVersion: string | null; branchName: string | null; branchCode: string | null; lastSnapshotDate: string | null
}
export interface SiteKey { site: CloudSite; key: string }
export interface HubLink {
  linked: boolean; hubUrl: string | null; siteId: string | null; siteName: string | null; hubCompany: string | null; enabled: boolean; linkedAt: string | null; linkedByName: string | null
  lastPushAt: string | null; lastErrorAt: string | null; lastError: string | null; backfillFrom: string | null; isHub: boolean
}
export interface SystemInfo { product: string; version: string; deploymentMode: string; cloudHub?: boolean }
