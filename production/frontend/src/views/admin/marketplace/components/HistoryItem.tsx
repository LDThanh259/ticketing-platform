import { Card } from '../../../../components/card/Card';
import { TimelineRow } from '../../../../components/dataDisplay/TimelineRow';
import { historyItems } from '../variables/columnsData';

export function HistoryItem() {
  return (
    <Card>
      <h3 className="card-heading">History</h3>
      {historyItems.map((item, index) => (
        <TimelineRow
          key={item.title}
          title={item.title}
          date={item.date}
          index={index}
          arrLength={historyItems.length}
        />
      ))}
    </Card>
  );
}
