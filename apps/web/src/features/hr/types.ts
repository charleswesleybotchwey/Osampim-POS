export type EmploymentType = 'Permanent' | 'Contract' | 'Casual' | 'Intern'
export type EmployeeStatus = 'Active' | 'Suspended' | 'Terminated'
export type PayMethod = 'Bank' | 'MobileMoney' | 'Cash'
export type LeaveStatus = 'Pending' | 'Approved' | 'Rejected' | 'Cancelled'
export type LoanStatus = 'Pending' | 'Active' | 'Settled' | 'Rejected'
export type PayrollStatus = 'Draft' | 'Approved' | 'Paid'
export type MealType = 'Breakfast' | 'Lunch' | 'Supper'

export interface HrSettings { departments: string[]; ssnitEmployeePercent: number; ssnitEmployerPercent: number; payeBands: string; nonResidentPercent: number; monthlyHours: number; overtimeMultiplier: number; lateGraceMinutes: number; workDays: string; mealsPerDay: number; mealValue: number; annualLeaveDays: number }
export interface PayItem { componentId: string; code: string; name: string; kind: 'Earning' | 'Deduction'; amount: number; percent: number }
export interface EmployeeSummary { id: string; number: string; name: string; department: string; position: string; employmentType: EmploymentType; status: EmployeeStatus; phone: string | null; hireDate: string; hasPin: boolean; userId: string | null; onLeaveToday: boolean; clockedIn: boolean }
export interface Employee {
  id: string; number: string; firstName: string; lastName: string; otherNames: string | null; gender: string | null; dateOfBirth: string | null; phone: string | null; email: string | null
  address: string | null; emergencyContact: string | null; ghanaCard: string | null; ssnitNumber: string | null; department: string; position: string; employmentType: EmploymentType
  status: EmployeeStatus; hireDate: string; endDate: string | null; endReason: string | null; basicSalary: number; hourlyRate: number; payMethod: PayMethod; bankName: string | null
  bankAccount: string | null; momoNumber: string | null; ssnitExempt: boolean; nonResident: boolean; annualLeaveDays: number; userId: string | null; userName: string | null; hasPin: boolean
  qrToken: string; payItems: PayItem[]
}
export interface Component { id: string; code: string; name: string; kind: 'Earning' | 'Deduction'; taxable: boolean; isActive: boolean }
export interface Structure { id: string; name: string; basicSalary: number; items: PayItem[] }
export interface Shift { id: string; code: string; name: string; start: string; end: string; breakMinutes: number; color: string; isActive: boolean }
export interface Holiday { id: string; date: string; name: string }
export interface LeaveType { id: string; code: string; name: string; daysPerYear: number; paid: boolean; calendarDays: boolean; usesEmployeeEntitlement: boolean; isActive: boolean }
export interface Attendance { id: string; employeeId: string; employeeNumber: string; employeeName: string; department: string; date: string; clockIn: string; clockOut: string | null; method: string; shiftName: string | null; lateMinutes: number; workedMinutes: number; overtimeMinutes: number; overtimeApproved: boolean; note: string | null; editReason: string | null }
export interface AttendanceSummary { employeeId: string; employeeNumber: string; employeeName: string; department: string; daysWorked: number; lateDays: number; lateMinutes: number; hoursWorked: number; overtimeHours: number; approvedOvertimeHours: number; rosteredDays: number; absences: number }
export interface RosterCell { employeeId: string; date: string; shiftTypeId: string | null; note: string | null }
export interface Roster { from: string; to: string; employees: EmployeeSummary[]; cells: RosterCell[]; shifts: Shift[]; holidays: Holiday[]; leave: RosterCell[] }
export interface LeaveRequest { id: string; employeeId: string; employeeName: string; department: string; leaveTypeId: string; leaveType: string; paid: boolean; from: string; to: string; days: number; reason: string; status: LeaveStatus; requestedAt: string; decidedByName: string | null; decidedAt: string | null; decisionNote: string | null }
export interface LeaveBalance { leaveTypeId: string; code: string; name: string; paid: boolean; entitlement: number; taken: number; pending: number; remaining: number }
export interface Loan { id: string; number: string; employeeId: string; employeeName: string; kind: 'Loan' | 'Advance'; amount: number; instalment: number; balance: number; startPeriod: number; reason: string; status: LoanStatus; requestedAt: string; decidedByName: string | null; decidedAt: string | null; decisionNote: string | null }
export interface PayslipLine { kind: 'Earning' | 'Deduction' | 'Statutory' | 'Employer'; code: string; name: string; amount: number }
export interface Payslip {
  id: string; runId: string; year: number; month: number; runStatus: PayrollStatus; employeeId: string; employeeNumber: string; employeeName: string; department: string; position: string
  ssnitNumber: string | null; ghanaCard: string | null; payMethod: PayMethod; payTo: string | null; basic: number; allowances: number; overtime: number; gross: number; ssnitBase: number
  ssnitEmployee: number; ssnitEmployer: number; taxableIncome: number; paye: number; loanDeductions: number; otherDeductions: number; net: number; daysPaid: number; unpaidLeaveDays: number
  overtimeHours: number; hoursWorked: number; lines: PayslipLine[]
}
export interface PayrollRun { id: string; year: number; month: number; status: PayrollStatus; headcount: number; gross: number; ssnitEmployee: number; ssnitEmployer: number; paye: number; loanDeductions: number; otherDeductions: number; net: number; preparedAt: string; preparedBy: string | null; preparedByName: string; approvedByName: string | null; approvedAt: string | null; paidAt: string | null; paidByName: string | null; journalId: string | null; payslips: Payslip[] }
export interface Appraisal { id: string; employeeId: string; employeeName: string; period: string; date: string; reviewerName: string; overallScore: number; strengths: string | null; improvements: string | null; goals: string | null; status: 'Draft' | 'Shared' | 'Acknowledged'; employeeComment: string | null; acknowledgedAt: string | null; scores: { criterion: string; score: number; comment: string | null }[] }
export interface Meal { id: string; employeeId: string; employeeName: string; date: string; meal: MealType; value: number; charged: boolean; note: string | null; recordedAt: string }
export interface ClockResult { employeeId: string; employeeName: string; action: 'in' | 'out'; at: string; lateMinutes: number; workedMinutes: number; overtimeMinutes: number; shiftName: string | null }
export interface Me { employee: Employee; leave: LeaveBalance[]; leaveRequests: LeaveRequest[]; attendance: Attendance[]; roster: RosterCell[]; shifts: Shift[]; payslips: Payslip[]; loans: Loan[]; appraisals: Appraisal[]; clockedIn: boolean }
