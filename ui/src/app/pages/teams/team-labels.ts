// French labels shared by the teams table and the team detail panel.
import { CATEGORY_LABELS } from '../../models/category';

const ADMINISTRATION_LABELS: Record<string, string> = {
  none: 'Autre',
  gendarmerie: 'Gendarmerie',
  militaire: 'Militaire',
  penitancier: 'Pénitancier',
  municipale: 'Police Municipale',
  nationale: 'Police Nationale',
  pompier: 'Pompier'
};

export function administrationLabel(value: string): string {
  return ADMINISTRATION_LABELS[value] ?? value;
}

export function categoryLabel(value: string): string {
  return CATEGORY_LABELS[value] ?? value;
}
