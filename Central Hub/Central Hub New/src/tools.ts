import type { ToolDefinition } from './contract';

const string = { type: 'string', minLength: 1, maxLength: 8000 };
const list = (items: object, maxItems = 16) => ({ type: 'array', items, maxItems });
const object = (properties: Record<string, object>) => ({ type: 'object', properties, required: Object.keys(properties), additionalProperties: false });
export const tools: ToolDefinition[] = [
  {
    name: 'hub_route', execution: 'hub',
    description: 'Use Hub CI and Router to derive the current operation/stage and independent portions; propose zero or more Catalog package IDs for each portion. Reinvoke only for a material scope change. This does not authorize external actions.',
    inputSchema: object({ operation: string, stage: string, objective: string, completionCriteria: string,
      portions: { ...list(object({ portionId: string, scope: string, packageIds: list(string) })), minItems: 1 } }),
  },
  {
    name: 'hub_resolve_portions', execution: 'hub',
    description: 'After reading the selected entrypoints, select only their material leaves and assess scope, coverage, protected state and semantic conflicts. Include every current portion. Use blocked when required evidence/tools or a conflict prevent its completion. Return the supported independent portions without inventing missing evidence.',
    inputSchema: object({ portions: { ...list(object({ portionId: string,
      packages: list(object({ packageId: string, leafIds: list(string) })),
      coverage: { type: 'string', enum: ['sufficient', 'blocked'] }, reason: string, conflicts: list(string) })), minItems: 1 } }),
  },
  {
    name: 'hub_source_info', execution: 'hub',
    description: 'Read the exact already-selected control source and return its observed identity, version and line count. Safe local inspection only; no user file access, search or external research. Use when the user asks to inspect/check the source or when needed for that portion.',
    inputSchema: object({ portionId: string, moduleId: string }),
  },
];
