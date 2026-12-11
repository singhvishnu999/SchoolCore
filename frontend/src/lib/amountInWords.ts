const ONES = [
  '', 'One', 'Two', 'Three', 'Four', 'Five', 'Six', 'Seven', 'Eight', 'Nine', 'Ten',
  'Eleven', 'Twelve', 'Thirteen', 'Fourteen', 'Fifteen', 'Sixteen', 'Seventeen', 'Eighteen', 'Nineteen',
]
const TENS = ['', '', 'Twenty', 'Thirty', 'Forty', 'Fifty', 'Sixty', 'Seventy', 'Eighty', 'Ninety']

function belowHundred(n: number): string {
  if (n < 20) return ONES[n]
  const unit = n % 10
  return unit ? `${TENS[Math.floor(n / 10)]} ${ONES[unit]}` : TENS[Math.floor(n / 10)]
}

function belowThousand(n: number): string {
  const hundreds = Math.floor(n / 100)
  const rest = n % 100
  return [hundreds ? `${ONES[hundreds]} Hundred` : '', rest ? belowHundred(rest) : ''].filter(Boolean).join(' ')
}

/** A whole number in words with Indian grouping: thousand, lakh (1,00,000), crore (1,00,00,000). */
export function integerInIndianWords(n: number): string {
  if (!Number.isFinite(n) || n < 0) throw new RangeError(`Not a non-negative number: ${n}`)
  n = Math.floor(n)
  if (n === 0) return 'Zero'
  const parts: string[] = []
  const crore = Math.floor(n / 10_000_000)
  let rest = n % 10_000_000
  // Beyond 99 crore the crore count is itself read in Indian words ("One Hundred Twenty Crore").
  if (crore) parts.push(`${integerInIndianWords(crore)} Crore`)
  const lakh = Math.floor(rest / 100_000)
  rest %= 100_000
  if (lakh) parts.push(`${belowHundred(lakh)} Lakh`)
  const thousand = Math.floor(rest / 1000)
  rest %= 1000
  if (thousand) parts.push(`${belowHundred(thousand)} Thousand`)
  if (rest) parts.push(belowThousand(rest))
  return parts.join(' ')
}

/**
 * Rupee amount in words as printed on Indian receipts, e.g. 125050.5 ->
 * "Rupees One Lakh Twenty Five Thousand Fifty and Fifty Paise Only". Works in whole paise, so 0.1 + 0.2 is 30 paise.
 */
export function amountInWords(amount: number): string {
  const totalPaise = Math.round(Math.abs(amount) * 100)
  const rupees = Math.floor(totalPaise / 100)
  const paise = totalPaise % 100
  if (rupees === 0 && paise > 0) return `${belowHundred(paise)} Paise Only`
  const words = `Rupees ${integerInIndianWords(rupees)}`
  return paise ? `${words} and ${belowHundred(paise)} Paise Only` : `${words} Only`
}
