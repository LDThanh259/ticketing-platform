import { Card } from '../../../../components/card/Card';

const details = [
  { label: 'Education', value: 'Stanford University' },
  { label: 'Languages', value: 'English, Spanish, Vietnamese' },
  { label: 'Department', value: 'Product Design' },
  { label: 'Work History', value: 'Horizon UI, Google, Facebook' },
  { label: 'Organization', value: 'Simmmple Web LLC' },
  { label: 'Birthdate', value: '20 July 1986' },
];

export function Information() {
  return (
    <Card>
      <h3 className="card-heading">General Information</h3>
      <div className="info-grid">
        {details.map((detail) => (
          <div key={detail.label} className="info-row">
            <span>{detail.label}</span>
            <strong>{detail.value}</strong>
          </div>
        ))}
      </div>
    </Card>
  );
}
