import type { PolicyLineOfBusiness } from './quote.types'

export interface ClaimsHandlerAssignment {
  id: string
  claimsHandlerId: string
  claimsHandlerName: string
  programConfigurationId?: string | null
  programName?: string | null
  carrierId?: string | null
  carrierName?: string | null
  lineOfBusiness?: PolicyLineOfBusiness | null
  state?: string | null
  isActive: boolean
  effectiveDate?: string | null
  expirationDate?: string | null
  notes?: string | null
}

export interface ClaimsHandlerUpsert {
  name: string
  contactName?: string | null
  phone?: string | null
  tollFreePhone?: string | null
  fax?: string | null
  email?: string | null
  website?: string | null
  addressLine1?: string | null
  addressLine2?: string | null
  city?: string | null
  state?: string | null
  zipCode?: string | null
  reportingInstructions?: string | null
  notes?: string | null
  isActive: boolean
}

export interface ClaimsHandler extends ClaimsHandlerUpsert {
  id: string
  assignments: ClaimsHandlerAssignment[]
}

export interface ClaimsHandlerAssignmentUpsert {
  claimsHandlerId: string
  programConfigurationId?: string | null
  carrierId?: string | null
  lineOfBusiness?: PolicyLineOfBusiness | null
  state?: string | null
  isActive: boolean
  effectiveDate?: string | null
  expirationDate?: string | null
  notes?: string | null
}
