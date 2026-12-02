// French labels shared by the teams table and the team detail panel.
import { ADMINISTRATION_LABELS } from '../../models/administration';
import { CATEGORY_LABELS } from '../../models/category';

export function administrationLabel(value: string): string {
  return ADMINISTRATION_LABELS[value] ?? value;
}

export function categoryLabel(value: string): string {
  return CATEGORY_LABELS[value] ?? value;
}
