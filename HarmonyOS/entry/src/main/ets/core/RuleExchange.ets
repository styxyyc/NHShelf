import type { SavedRule, SmartRule } from './Models'
import { languageCode } from './SmartShelf'

interface PortableRule {
  name:string
  state:string
  query:string
  language:string
  minPages:number
  multiOnly:boolean
}

export interface RuleDocument {
  version:number
  rules:PortableRule[]
}

export interface RulePreview {
  additions:SavedRule[]
  conflicts:number
  unsupported:number
}

function valid(row:PortableRule):boolean {
  return !!row && typeof row.name === 'string' && row.name.trim().length > 0 && row.name.length <= 28 &&
    !/[\x00-\x1f\x7f-\x9f]/.test(row.name) && typeof row.query === 'string' && row.query.length <= 120 &&
    !/[\x00-\x1f\x7f-\x9f]/.test(row.query) && ['all','unread','reading','finished'].includes(row.state) &&
    ['','zh','ja','en','ko','multi','und'].includes(row.language) && row.multiOnly === false &&
    Object.keys(row).length === 6 && Number.isInteger(row.minPages) && row.minPages >= 0 && row.minPages <= 20000
}

export function ruleDocument(rules:SavedRule[]):RuleDocument {
  const names = new Set<string>()
  const doc:RuleDocument = {version:1,rules:[]}
  for (const item of rules) {
    const rule = item.rule
    const row:PortableRule = {name:item.name,state:rule.state,query:rule.query,
      language:languageCode(rule.language),minPages:rule.minPages,multiOnly:false}
    if (!valid(row)) continue
    row.name = row.name.trim()
    const key = row.name.toLowerCase()
    if (names.has(key)) continue
    names.add(key)
    doc.rules.push(row)
  }
  return doc
}

export function exportRules(rules:SavedRule[]):string {
  return JSON.stringify(ruleDocument(rules))
}

export function previewRules(text:string, existing:SavedRule[]):RulePreview {
  const doc = JSON.parse(text.trim()) as RuleDocument
  if (!doc || doc.version !== 1 || !Array.isArray(doc.rules) || Object.keys(doc).length !== 2) {
    throw new Error('规则文件或版本不支持')
  }
  const plan:RulePreview = {additions:[],conflicts:0,unsupported:0}
  const names = new Set<string>(existing.map((item:SavedRule) => item.name.trim().toLowerCase()))
  for (const row of doc.rules) {
    if (!valid(row)) {
      plan.unsupported++
      continue
    }
    const name = row.name.trim()
    if (names.has(name.toLowerCase())) {
      plan.conflicts++
      continue
    }
    names.add(name.toLowerCase())
    const rule:SmartRule = {state:row.state,query:row.query,language:row.language,minPages:row.minPages}
    const item:SavedRule = {name:name,rule:rule}
    plan.additions.push(item)
  }
  return plan
}
