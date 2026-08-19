import { useState } from 'react';
import { Card } from '../../../../components/card/Card';
import { IconBox } from '../../../../components/icons/IconBox';
import { SwitchField } from '../../../../components/fields/SwitchField';
import { TransparentMenu } from '../../../../components/menu/TransparentMenu';

const initialTasks = [
  { label: 'Landing Page Design', done: false },
  { label: 'Dashboard Builder', done: true },
  { label: 'Mobile App Design', done: true },
  { label: 'Illustrations', done: false },
  { label: 'Promotional LP', done: true },
];

export function Tasks() {
  const [tasks, setTasks] = useState(initialTasks);

  const toggleTask = (index: number) => {
    setTasks((current) =>
      current.map((task, taskIndex) => (taskIndex === index ? { ...task, done: !task.done } : task))
    );
  };

  return (
    <Card className="chart-card">
      <div className="chart-card-header">
        <div className="chart-card-title-row">
          <IconBox>☑️</IconBox>
          <strong className="chart-card-title">Tasks</strong>
        </div>
        <TransparentMenu
          ariaLabel="Tasks menu"
          items={[
            { label: 'Add task', icon: '➕' },
            { label: 'Clear completed', icon: '🗑️' },
          ]}
        />
      </div>
      <div className="tasks-list">
        {tasks.map((task, index) => (
          <SwitchField
            key={task.label}
            label={task.label}
            checked={task.done}
            onChange={() => toggleTask(index)}
          />
        ))}
      </div>
    </Card>
  );
}
