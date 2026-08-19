import { useState } from 'react';
import { Card } from '../../../../components/card/Card';
import { InputField } from '../../../../components/fields/InputField';

export function General() {
  const [firstName, setFirstName] = useState('Esthera');
  const [lastName, setLastName] = useState('Jackson');
  const [email, setEmail] = useState('esthera@simmmple.com');
  const [location, setLocation] = useState('United States');
  const [bio, setBio] = useState('Buy me a coffee 🍵');

  return (
    <Card>
      <h3 className="card-heading">General Information</h3>
      <form
        onSubmit={(event) => {
          event.preventDefault();
          alert('Profile updated (demo)');
        }}
      >
        <div className="filter-row">
          <InputField
            label="First Name"
            value={firstName}
            onChange={(e) => setFirstName(e.target.value)}
          />
          <InputField
            label="Last Name"
            value={lastName}
            onChange={(e) => setLastName(e.target.value)}
          />
        </div>
        <div className="filter-row">
          <InputField
            label="Email Address"
            type="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
          />
          <InputField
            label="Location"
            value={location}
            onChange={(e) => setLocation(e.target.value)}
          />
        </div>
        <div className="form-group">
          <label className="form-label" htmlFor="profile-bio">
            About me
          </label>
          <textarea
            id="profile-bio"
            className="form-input"
            rows={4}
            value={bio}
            onChange={(e) => setBio(e.target.value)}
          />
        </div>
        <button type="submit" className="btn btn-primary">
          Save Changes
        </button>
      </form>
    </Card>
  );
}
