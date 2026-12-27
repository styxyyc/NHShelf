export const translate: (model: string, language: string, text: string) => Promise<string>;
export const cancel: () => void;
export const release: () => Promise<string>;
