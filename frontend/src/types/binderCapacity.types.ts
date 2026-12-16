import type { PolicyLineOfBusiness } from './quote.types'

export type BinderCapacityPremiumBasis = 'Gross' | 'NetOfCommission'
export type BinderCapacityStatus = 'Ok' | 'Warning' | 'OverLimit'

export interface BinderCapacityLimitUpsert {
  programCarrierLineOfBusinessId: string
  stateCode: string | null
  binderReference: string | null
  periodStart: string
  periodEnd: string
  premiumLimit: number
  premiumBasis: BinderCapacityPremiumBasis
  warnAtPercent: number
  blockAtPercent: number
  isActive: boolean
  notes: string | null
}

export interface BinderCapacityUtilization {
  id: string
  programCarrierLineOfBusinessId: string
  programId: string
  programName: string
  carrierId: string
  carrierName: string
  lineOfBusiness: PolicyLineOfBusiness
  stateCode: string | null
  binderReference: string | null
  periodStart: string
  periodEnd: string
  premiumLimit: number
  premiumBasis: BinderCapacityPremiumBasis
  warnAtPercent: number
  blockAtPercent: number
  isActive: boolean
  notes: string | null
  writtenPremium: number
  remainingPremium: number
  utilizationPercent: number
  policyCount: number
  status: BinderCapacityStatus
}

export interface BinderCapacityQuoteImpact {
  limit: BinderCapacityUtilization
  quotePremium: number
  projectedWrittenPremium: number
  projectedUtilizationPercent: number
  projectedStatus: BinderCapacityStatus
}

export interface BinderCapacityQuoteCheck {
  quoteId: string
  effectiveDate: string
  overallStatus: BinderCapacityStatus
  requiresAuthorityApproval: boolean
  message: string | null
  limits: BinderCapacityQuoteImpact[]
}
