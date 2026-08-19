import { MiniStatistics } from '../../../components/card/MiniStatistics';
import { IconBox } from '../../../components/icons/IconBox';
import { MiniCalendar } from '../../../components/calendar/MiniCalendar';
import { TimelineRow } from '../../../components/dataDisplay/TimelineRow';
import { CheckTable } from './components/CheckTable';
import { ComplexTable } from './components/ComplexTable';
import { DailyTraffic } from './components/DailyTraffic';
import { PieCard } from './components/PieCard';
import { Tasks } from './components/Tasks';
import { TotalSpent } from './components/TotalSpent';
import { UserActivity } from './components/UserActivity';
import { WeeklyRevenue } from './components/WeeklyRevenue';

const activity = [
  { title: 'Sell order', date: '12 JAN 9:10 PM' },
  { title: 'New user signed up', date: '12 JAN 8:40 PM' },
  { title: 'Role permission updated', date: '12 JAN 7:10 PM' },
];

export default function DashboardDefault() {
  return (
    <div className="view-page">
      <div className="stat-grid">
        <MiniStatistics name="Earnings" value="$350.4" startContent={<IconBox>📊</IconBox>} />
        <MiniStatistics
          name="Spend this month"
          value="$642.39"
          startContent={<IconBox>💰</IconBox>}
        />
        <MiniStatistics
          growth="+23%"
          name="Sales"
          value="$574.34"
          startContent={<IconBox>📈</IconBox>}
        />
        <MiniStatistics name="Your balance" value="$1,000" startContent={<IconBox>🏦</IconBox>} />
        <MiniStatistics name="New Tasks" value="154" startContent={<IconBox>✅</IconBox>} />
        <MiniStatistics name="Total Projects" value="2935" startContent={<IconBox>🗂️</IconBox>} />
      </div>

      <div className="view-grid-2">
        <TotalSpent />
        <WeeklyRevenue />
      </div>

      <div className="view-grid-3">
        <DailyTraffic />
        <PieCard />
        <UserActivity />
      </div>

      <div className="view-grid-2">
        <Tasks />
        <div className="view-stack">
          <MiniCalendar selectRange />
          <div className="ui-timeline-card">
            <h3 className="card-heading">User Activity</h3>
            {activity.map((item, index) => (
              <TimelineRow
                key={item.title}
                title={item.title}
                date={item.date}
                index={index}
                arrLength={activity.length}
              />
            ))}
          </div>
        </div>
      </div>

      <div className="view-grid-2">
        <CheckTable />
        <ComplexTable />
      </div>
    </div>
  );
}
