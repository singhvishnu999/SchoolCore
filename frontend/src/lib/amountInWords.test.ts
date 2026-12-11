import { describe, expect, it } from 'vitest'
import { amountInWords, integerInIndianWords } from './amountInWords'

describe('integerInIndianWords', () => {
  it.each([
    [0, 'Zero'],
    [7, 'Seven'],
    [15, 'Fifteen'],
    [40, 'Forty'],
    [99, 'Ninety Nine'],
    [100, 'One Hundred'],
    [101, 'One Hundred One'],
    [1000, 'One Thousand'],
    [1250, 'One Thousand Two Hundred Fifty'],
    [99_999, 'Ninety Nine Thousand Nine Hundred Ninety Nine'],
    [100_000, 'One Lakh'],
    [125_050, 'One Lakh Twenty Five Thousand Fifty'],
    [1_000_000, 'Ten Lakh'],
    [9_999_999, 'Ninety Nine Lakh Ninety Nine Thousand Nine Hundred Ninety Nine'],
    [10_000_000, 'One Crore'],
    [12_345_678, 'One Crore Twenty Three Lakh Forty Five Thousand Six Hundred Seventy Eight'],
    [1_200_000_000, 'One Hundred Twenty Crore'],
  ])('%i -> %s', (n, words) => {
    expect(integerInIndianWords(n)).toBe(words)
  })

  it('rejects negative numbers', () => {
    expect(() => integerInIndianWords(-1)).toThrow(RangeError)
  })
})

describe('amountInWords', () => {
  it('whole rupees', () => {
    expect(amountInWords(1100)).toBe('Rupees One Thousand One Hundred Only')
  })

  it('rupees and paise', () => {
    expect(amountInWords(1250.5)).toBe('Rupees One Thousand Two Hundred Fifty and Fifty Paise Only')
    expect(amountInWords(250_000.05)).toBe('Rupees Two Lakh Fifty Thousand and Five Paise Only')
  })

  it('lakh and crore', () => {
    expect(amountInWords(1_50_00_000)).toBe('Rupees One Crore Fifty Lakh Only')
    expect(amountInWords(3_05_000.99)).toBe('Rupees Three Lakh Five Thousand and Ninety Nine Paise Only')
  })

  it('paise only and zero', () => {
    expect(amountInWords(0.75)).toBe('Seventy Five Paise Only')
    expect(amountInWords(0)).toBe('Rupees Zero Only')
  })

  it('is exact for floating-point sums', () => {
    // 1000.3 + 250.6 = 1250.8999999999999
    expect(amountInWords(1000.3 + 250.6)).toBe('Rupees One Thousand Two Hundred Fifty and Ninety Paise Only')
  })
})
