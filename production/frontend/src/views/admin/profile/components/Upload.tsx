import { Card } from '../../../../components/card/Card';
import { Dropzone } from './Dropzone';

export function Upload() {
  return (
    <Card>
      <h3 className="card-heading">Upload Profile Picture</h3>
      <Dropzone />
      <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: '1rem' }}>
        <button type="button" className="btn btn-primary">
          Upload
        </button>
      </div>
    </Card>
  );
}
