// Player and team category: wire values (backend Models/Categories.cs) and their French labels.
export const CATEGORY_OPTIONS: readonly { value: string; label: string }[] = [
    { value: 'man', label: 'Homme' },
    { value: 'woman', label: 'Femme' },
    { value: 'mixt', label: 'Mixte' },
];

export const CATEGORY_LABELS: Record<string, string> = Object.fromEntries(
    CATEGORY_OPTIONS.map(o => [o.value, o.label])
);
