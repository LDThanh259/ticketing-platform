import { useState } from 'react';
import { Card } from '../../../../components/card/Card';
import { SwitchField } from '../../../../components/fields/SwitchField';

const initialNotifications = [
  { label: 'Item update notifications', description: 'Daily digest', enabled: true },
  { label: 'Item comment notifications', description: 'Weekly digest', enabled: false },
  { label: 'Buyer review notifications', description: 'Immediately', enabled: true },
  { label: 'Rating reminders notifications', description: 'Immediately', enabled: true },
];

export function Notifications() {
  const [notifications, setNotifications] = useState(initialNotifications);

  const toggle = (index: number) => {
    setNotifications((current) =>
      current.map((item, itemIndex) =>
        itemIndex === index ? { ...item, enabled: !item.enabled } : item
      )
    );
  };

  return (
    <Card>
      <h3 className="card-heading">Notifications</h3>
      <div className="tasks-list">
        {notifications.map((item, index) => (
          <SwitchField
            key={item.label}
            label={item.label}
            description={item.description}
            checked={item.enabled}
            onChange={() => toggle(index)}
          />
        ))}
      </div>
    </Card>
  );
}
